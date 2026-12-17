-- Operação transacional de SLA e notificações; nenhum dado existente é apagado.
alter table public.tasks add column if not exists sla_revision bigint not null default 0;

create or replace function private.guard_sla_revision()
returns trigger language plpgsql set search_path='' as $$
begin
  if new.sla_revision is distinct from old.sla_revision then
    raise exception 'A revisão de SLA é gerenciada pelo sistema';
  end if;
  return new;
end $$;
revoke all on function private.guard_sla_revision() from public, anon, authenticated;
drop trigger if exists guard_sla_revision on public.tasks;
create trigger guard_sla_revision before update of sla_revision on public.tasks
for each row execute function private.guard_sla_revision();

create or replace function private.set_task_sla()
returns trigger language plpgsql security definer set search_path='' as $$
declare owner_team uuid;
begin
  if tg_op='INSERT' or new.sla_minutes is distinct from old.sla_minutes then
    new.sla_revision := coalesce(new.sla_revision,0)+1;
    if new.sla_minutes is null or new.sla_minutes<=0 then
      new.sla_due_at:=null; new.sla_level:=null;
    else
      select profile.team_id into owner_team from public.boards board
      left join public.profiles profile on profile.id=board.owner_id where board.id=new.board_id;
      new.sla_due_at:=private.business_due(now(),new.sla_minutes,owner_team); new.sla_level:='normal';
    end if;
  end if;
  return new;
end $$;

-- O perfil do quadro não pode apagar SLA escolhido para uma atividade.
drop trigger if exists clear_sla_outside_service_profile on public.boards;

-- Insere o campo na RPC existente sem modificar seus outros casos ou permissões.
do $$ declare definition text; marker text := E'    else raise exception ''Campo inválido'';'; begin
 definition := pg_get_functiondef('public.edit_grid_activity(uuid,bigint,text,text)'::regprocedure);
 if position(marker in definition)=0 then raise exception 'Definição inesperada de edit_grid_activity'; end if;
 execute replace(definition,marker, E'    when ''sla'' then\n      if not exists(select 1 from public.tasks where id=p_id and (custom_fields->>''activity_project''=''Suporte'' or sla_minutes is not null)) then raise exception ''SLA disponível para atividade de suporte''; end if;\n      if p_value is not null and (p_value !~ ''^[0-9]{1,7}$'' or p_value::bigint > 6000000) then raise exception ''SLA inválido''; end if;\n      update public.tasks set sla_minutes=nullif(p_value,'''')::integer where id=p_id;\n' || marker);
end $$;

create or replace function private.generate_sla_alerts()
returns integer language plpgsql security definer set search_path='' as $$
declare t record; recipient uuid; level text; dedup text; total integer:=0;
begin
 for t in select x.*,b.owner_id,p.team_id as owner_team from public.tasks x
   join public.boards b on b.id=x.board_id left join public.profiles p on p.id=b.owner_id
   where x.archived_at is null and x.status<>'done' and x.sla_due_at is not null
   for update of x skip locked
 loop
   if now() >= private.business_due(t.sla_due_at,60,t.owner_team) then level:='escalated';
   elsif now() >= t.sla_due_at then level:='breached';
   elsif private.business_due(now(),60,t.owner_team) >= t.sla_due_at then level:='warning';
   else continue; end if;
   recipient:=case when level='escalated' then coalesce(t.accountable_owner_id,t.owner_id) else coalesce(t.assigned_to,t.accountable_owner_id,t.owner_id) end;
   dedup:='sla:'||t.id||':'||level||case when t.sla_revision=0 then '' else ':'||t.sla_revision end;
   insert into public.notifications(recipient_id,user_id,task_id,board_id,type,title,message,action_url,priority,deduplication_key)
   values(recipient,recipient,t.id,t.board_id,'sla_'||level,
     case level when 'warning' then 'SLA próximo do limite' when 'breached' then 'SLA violado' else 'SLA escalonado' end,
     t.title,'/Boards/Details/'||t.board_id,case when level='warning' then 'normal' else 'high' end,dedup)
   on conflict(deduplication_key) where deduplication_key is not null do nothing;
   update public.tasks set sla_level=level where id=t.id and sla_level is distinct from level;
   total:=total+1;
 end loop;
 return total;
end $$;
