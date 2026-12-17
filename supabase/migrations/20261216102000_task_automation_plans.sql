-- The normal user RPC takes both passes under the original session and transaction rules.
create table if not exists private.task_automation_requests (
  id uuid primary key default gen_random_uuid(),
  actor uuid not null,
  rpc text not null,
  plans jsonb,
  ready boolean not null default false,
  expires_at timestamptz not null default (clock_timestamp() + interval '2 minutes')
);
create index if not exists task_automation_requests_expiry_idx on private.task_automation_requests(expires_at);
create table if not exists private.task_automation_observations (
  request_id uuid references private.task_automation_requests(id) on delete cascade,
  step integer not null,
  snapshot jsonb not null,
  task_id uuid not null,
  task_version bigint not null,
  primary key(request_id,step),
  unique(request_id,task_id,task_version)
);
revoke all on private.task_automation_requests, private.task_automation_observations from public,anon,authenticated,service_role;

create or replace function public.stage_task_automation(p_actor uuid,p_rpc text,p_plan text,p_replace uuid)
returns uuid language plpgsql security definer set search_path='' as $$
declare staged uuid; plans jsonb := p_plan::jsonb;
begin
  if p_actor is null or p_rpc is null or length(p_rpc)>70 or p_rpc !~ '^[a-z_]+$'
    or (plans is not null and jsonb_typeof(plans) is distinct from 'object') then
    raise exception 'Solicitação de automação inválida.';
  end if;
  delete from private.task_automation_requests q where q.id in (
    select id from private.task_automation_requests where expires_at<=clock_timestamp()
    order by expires_at limit 128 for update skip locked);
  if p_replace is not null then
    delete from private.task_automation_requests where id=p_replace and actor=p_actor and rpc=p_rpc;
  end if;
  insert into private.task_automation_requests(actor,rpc,plans) values (p_actor,p_rpc,plans)
    returning id into staged;
  return staged;
end $$;
revoke all on function public.stage_task_automation(uuid,text,text,uuid) from public,anon,authenticated;
grant execute on function public.stage_task_automation(uuid,text,text,uuid) to service_role;

create or replace function private.task_automation_request()
returns private.task_automation_requests language plpgsql set search_path='' as $$
declare request private.task_automation_requests;
  token text := nullif(current_setting('request.headers',true),'')::jsonb->>'x-pulseboard-automation-token';
begin
  if token is null then return null; end if;
  if token !~ '^[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}$' then
    raise exception using errcode='PBA02', message='Plano de automação indisponível.';
  end if;
  select q.* into request from private.task_automation_requests q
  where q.id=token::uuid and q.actor=(select auth.uid()) and q.expires_at>clock_timestamp()
    and current_setting('request.path',true)='/rpc/'||q.rpc for update;
  if not found then
    raise exception using errcode='PBA02', message='Plano de automação indisponível.';
  end if;
  return request;
end $$;
revoke all on function private.task_automation_request() from public,anon,authenticated,service_role;

create or replace function private.task_automation_snapshot(p_old public.tasks,p_new public.tasks,p_owner uuid)
returns jsonb language plpgsql set search_path='' as $$
declare r record; target uuid; days integer; stage_exists boolean; rules jsonb := '[]';
begin
  for r in select a.id,a.title,a.trigger_type,a.trigger_value,a.action_type,a.action_payload from public.automations a
    where a.is_active and a.board_id=p_new.board_id and
      ((a.trigger_type='status_change' and p_new.status is distinct from p_old.status and a.trigger_value=p_new.status)
       or (a.trigger_type='priority_change' and p_new.priority is distinct from p_old.priority and a.trigger_value=p_new.priority)
       or (a.trigger_type='assignment_change' and p_new.assigned_to is distinct from p_old.assigned_to))
  loop
    target:=null; days:=null; stage_exists:=false;
    if r.action_type='assign_user' then
      begin target:=r.action_payload::uuid; exception when invalid_text_representation then target:=null; end;
      if not exists(select from public.profiles p where id=target and is_active) then target:=null; end if;
    elsif r.action_type='move_status' then
      stage_exists:=exists(select from public.boards b
        cross join lateral jsonb_array_elements(coalesce(b.settings,'[]'::jsonb)) c
        where b.id=p_new.board_id and c->>'id'=r.action_payload);
    elsif r.action_type='set_due_days' then
      begin days:=r.action_payload::integer; exception when invalid_text_representation then days:=null; end;
    end if;
    rules:=rules||jsonb_build_array(jsonb_build_object('id',r.id,'title',r.title,'trigger',r.trigger_type,
      'triggerValue',r.trigger_value,'action',r.action_type,
      'value',r.action_payload,'activeAssignee',target,'existingStage',stage_exists,'dueDays',days));
  end loop;

  if jsonb_array_length(rules)=0 then return null; end if;
  return jsonb_build_object('taskId',p_old.id,'version',p_old.row_version,'boardId',p_new.board_id,'boardOwner',p_owner,
    'before',jsonb_build_object('stage',p_old.status,'priority',p_old.priority,'assignee',p_old.assigned_to),
    'after',jsonb_build_object('stage',p_new.status,'priority',p_new.priority,'assignee',p_new.assigned_to),
    'today',current_date,'hour',to_char(now(),'YYYYMMDDHH24'),'rules',rules);
end $$;
revoke all on function private.task_automation_snapshot(public.tasks,public.tasks,uuid) from public,anon,authenticated,service_role;

create or replace function public.execute_task_automations()
returns trigger language plpgsql security definer set search_path='' as $$
declare
  request private.task_automation_requests; snapshot jsonb; staged jsonb; decision jsonb; rule jsonb;
  step integer; target uuid; days integer; owner_id uuid; notify_rule boolean;
begin
  if pg_trigger_depth()>1 or (new.status,new.priority,new.assigned_to) is not distinct from
    (old.status,old.priority,old.assigned_to) then return new; end if;
  request:=private.task_automation_request();
  select b.owner_id into owner_id from public.boards b where b.id=new.board_id;
  snapshot:=private.task_automation_snapshot(old,new,owner_id);
  if snapshot is null then return new; end if;

  if request.id is not null then
    step:=coalesce(nullif(current_setting('pulseboard.automation_step',true),'')::integer,0);
    perform set_config('pulseboard.automation_step',(step+1)::text,true);
    insert into private.task_automation_observations(request_id,step,snapshot,task_id,task_version)
      values(request.id,step,snapshot,old.id,old.row_version) on conflict do nothing;
    if not found then
      raise exception using errcode='PBA02', message='A mesma versão foi avaliada mais de uma vez.';
    end if;
    if request.plans is not null then
      staged:=request.plans->(old.id::text||':'||old.row_version::text);
      if staged->'snapshot' is distinct from snapshot then
        raise exception using errcode='PBA02', message='As condições da automação mudaram.';
      end if;
      decision:=staged->'decision';
      if jsonb_typeof(decision) is distinct from 'object' then
        raise exception using errcode='PBA02', message='Resultado de automação indisponível.';
      end if;
      if decision->>'stage' is not null then new.status:=decision->>'stage'; end if;
      if decision->>'priority' is not null then new.priority:=decision->>'priority'; end if;
      if decision->>'assignee' is not null then new.assigned_to:=(decision->>'assignee')::uuid; end if;
      if decision->>'dueDate' is not null then new.due_date:=(decision->>'dueDate')::date; end if;
    end if;
  end if;

  for rule in select value from jsonb_array_elements(snapshot->'rules')
  loop
    if decision is null then
      -- Existing callers and the rollback-only observation use the previous effects.
      case rule->>'action'
        when 'assign_user' then
          target:=(rule->>'activeAssignee')::uuid;
          if target is not null then new.assigned_to:=target; end if;
        when 'move_status' then
          if (rule->>'existingStage')::boolean then new.status:=rule->>'value'; end if;
        when 'set_priority' then
          if rule->>'value' in ('low','medium','high','critical') then new.priority:=rule->>'value'; end if;
        when 'set_due_days' then
          days:=(rule->>'dueDays')::integer;
          if days between 0 and 3650 then new.due_date:=current_date+days; end if;
        else null;
      end case;
      notify_rule:=rule->>'action'='notify_manager';
    else
      if not (decision->'firedRules' @> jsonb_build_array(rule->'id')) then continue; end if;
      notify_rule:=decision->'notifications' @> jsonb_build_array(rule->'id');
    end if;
    if notify_rule then
      insert into public.notifications(recipient_id,user_id,actor_id,task_id,board_id,type,title,message,action_url,priority,deduplication_key)
      values(owner_id,owner_id,(select auth.uid()),new.id,new.board_id,'automation','Automação: '||(rule->>'title'),
        new.title,'/Boards/Details/'||new.board_id,'normal','automation:'||(rule->>'id')||':'||new.id||':'||(snapshot->>'hour'))
      on conflict(deduplication_key) where deduplication_key is not null do nothing;
    end if;
    if (select auth.uid()) is not null then
      insert into public.activity_log(task_id,board_id,user_id,action,details)
      values(new.id,new.board_id,(select auth.uid()),'automation_fired',
        jsonb_build_object('automation',rule->>'title','action',rule->>'action'));
    end if;
  end loop;
  return new;
end $$;
revoke all on function public.execute_task_automations() from public,anon,authenticated;

create or replace function private.finish_task_automation_request()
returns trigger language plpgsql security definer set search_path='' as $$
declare request private.task_automation_requests; observations jsonb;
begin
  request:=private.task_automation_request();
  if request.id is null then return null; end if;

  if request.plans is null then
    select jsonb_agg(o.snapshot order by o.step) into observations
    from private.task_automation_observations o where o.request_id=request.id;
    if observations is not null then
      raise exception using errcode='PBA01', message='Avaliação de automações requerida.', detail=observations::text;
    end if;
  elsif (select count(*) from jsonb_object_keys(request.plans)) <>
    coalesce(nullif(current_setting('pulseboard.automation_step',true),'')::integer,0) then
    raise exception using errcode='PBA02', message='As condições da automação mudaram.';
  end if;

  delete from private.task_automation_requests where id=request.id;
  return null;
end $$;
revoke all on function private.finish_task_automation_request() from public,anon,authenticated,service_role;

create or replace function private.mark_task_automation_request()
returns trigger language plpgsql security definer set search_path='' as $$
declare request private.task_automation_requests;
begin
  request:=private.task_automation_request();
  if request.id is not null and not request.ready then
    update private.task_automation_requests set ready=true where id=request.id;
  end if;
  return null;
end $$;
revoke all on function private.mark_task_automation_request() from public,anon,authenticated,service_role;

drop trigger if exists mark_task_automation_request on public.tasks;
create trigger mark_task_automation_request after update of status,priority,assigned_to on public.tasks
  for each statement execute function private.mark_task_automation_request();

drop trigger if exists finish_task_automation_request on private.task_automation_requests;
create constraint trigger finish_task_automation_request
  after update of ready on private.task_automation_requests
  deferrable initially deferred for each row when (new.ready and not old.ready)
  execute function private.finish_task_automation_request();
