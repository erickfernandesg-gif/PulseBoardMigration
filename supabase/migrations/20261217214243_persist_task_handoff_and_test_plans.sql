-- O aplicativo monta o plano. As RPCs conferem a sessão e a fotografia sob
-- bloqueio antes de gravar atividade, atribuições, conversa e auditoria juntas.
create or replace function public.persist_task_handoff_plan(
  p_task_id uuid, p_version bigint, p_operation text, p_to_user_id uuid, p_stage text,
  p_due_date timestamptz, p_estimated_minutes integer, p_notes text, p_criteria text,
  p_previous_assignment uuid, p_test_origin_stage text)
returns uuid language plpgsql security definer set search_path='' as $$
declare
  task public.tasks;
  actor uuid := auth.uid();
  previous_id uuid;
  next_id uuid;
begin
  if actor is null or not private.can_edit_task(p_task_id) then
    raise exception 'Sem permissão para transferir esta atividade.' using errcode='42501';
  end if;
  select * into task from public.tasks where id=p_task_id and archived_at is null for update;
  if not found or task.row_version is distinct from p_version then
    raise exception 'Atividade alterada ou indisponível. Atualize a página.';
  end if;
  if task.custom_fields ? 'testing' then raise exception 'Encerre a rodada pela ação de teste.'; end if;
  if p_operation is null or p_operation not in ('handoff','question','test')
    or nullif(btrim(p_stage),'') is null or p_estimated_minutes is null or p_estimated_minutes < 0 then
    raise exception 'Plano de repasse inválido.';
  end if;
  perform 1 from public.profiles where id=p_to_user_id and is_active for share;
  if not found then raise exception 'O novo executor está indisponível.'; end if;

  if p_operation='test' then
    if actor is distinct from task.assigned_to or p_to_user_id=actor or p_stage in (task.status,'done')
      or task.status='done' or p_test_origin_stage is distinct from task.status or p_due_date is not null
      or p_estimated_minutes<>0 or p_criteria is not null then
      raise exception 'Selecione outra pessoa e uma etapa de teste diferente da etapa atual.';
    end if;
  elsif p_operation='question' then
    if actor is distinct from task.assigned_to and not public.is_manager() then
      raise exception 'Somente o executor atual ou um gestor pode devolver a ação.' using errcode='42501';
    end if;
    if p_to_user_id=task.assigned_to or nullif(btrim(p_notes),'') is null or length(p_notes)>5000
      or p_stage is distinct from task.status or p_due_date is not null
      or p_estimated_minutes is distinct from task.estimated_minutes or p_criteria is not null then
      raise exception 'Plano de devolução com dúvida inválido.';
    end if;
  end if;

  select id into previous_id from public.task_assignments
    where task_id=p_task_id and to_user_id=task.assigned_to and status in ('pending','accepted')
    order by created_at desc,id desc limit 1 for update;
  if previous_id is distinct from p_previous_assignment then
    raise exception 'A etapa anterior mudou. Atualize a página.';
  end if;

  if p_operation='question' then
    insert into public.task_comments(task_id,user_id,content,message_type,created_at)
      values(p_task_id,actor,p_notes,'question',now());
  end if;
  update public.task_assignments set status='completed',completed_at=now(),updated_at=now()
    where task_id=p_task_id and status in ('pending','accepted');
  insert into public.task_assignments(task_id,from_user_id,to_user_id,assigned_by,stage,notes,
    acceptance_criteria,due_date,estimated_minutes,requires_acceptance,return_to_assignment_id)
    values(p_task_id,task.assigned_to,p_to_user_id,actor,p_stage,p_notes,p_criteria,
      case when p_operation='question' then task.due_date else p_due_date end,
      p_estimated_minutes,false,p_previous_assignment) returning id into next_id;
  if task.assigned_to is not null then
    insert into public.task_followers(task_id,user_id,reason) values(p_task_id,task.assigned_to,'handoff')
      on conflict(task_id,user_id) do nothing;
  end if;
  if task.accountable_owner_id is not null then
    insert into public.task_followers(task_id,user_id,reason) values(p_task_id,task.accountable_owner_id,'accountable')
      on conflict(task_id,user_id) do nothing;
  end if;

  update public.tasks set assigned_to=p_to_user_id,status=p_stage,workflow_state='inbox',
    due_date=coalesce(p_due_date,due_date),
    estimated_minutes=case when p_estimated_minutes>0 then p_estimated_minutes else estimated_minutes end,
    acceptance_by=null where id=p_task_id;
  if p_operation='test' then
    update public.tasks set custom_fields=custom_fields || jsonb_build_object('testing',
      jsonb_build_object('assignment',next_id,'development',p_test_origin_stage)) where id=p_task_id;
  end if;
  insert into public.activity_log(task_id,board_id,user_id,action,details)
    values(p_task_id,task.board_id,actor,'task_handed_off',
      jsonb_build_object('from',task.assigned_to,'to',p_to_user_id,'stage',p_stage));
  return next_id;
end $$;

create or replace function public.persist_task_test_return_plan(
  p_task uuid, p_round uuid, p_expected_version bigint, p_result text, p_note text,
  p_message text, p_assignment_status text, p_comment_type text, p_workflow_state text,
  p_return_to uuid, p_origin_stage text, p_previous_assignment uuid)
returns void language plpgsql security definer set search_path='' as $$
declare
  task public.tasks; round public.task_assignments; parent public.task_assignments;
  actor uuid := auth.uid(); note text := nullif(btrim(p_note),''); next_id uuid;
begin
  if actor is null or not private.can_edit_task(p_task) then
    raise exception 'Sem permissão para encerrar esta rodada.' using errcode='42501';
  end if;
  select * into task from public.tasks where id=p_task and archived_at is null for update;
  if not found or task.row_version is distinct from p_expected_version then
    raise exception 'Atividade alterada ou indisponível. Atualize a página.';
  end if;
  select * into round from public.task_assignments where id=p_round and task_id=p_task for update;
  if not found or actor is distinct from task.assigned_to or actor is distinct from round.to_user_id
    or task.custom_fields->'testing'->>'assignment' is distinct from p_round::text
    or round.status is distinct from 'accepted' then
    raise exception 'Somente o testador responsável pode encerrar a rodada.' using errcode='42501';
  end if;

  -- A RPC aceita a decisão da aplicação somente quando ela corresponde a uma
  -- transição permitida para a sessão e o estado bloqueado.
  if p_result is null or p_result not in ('approve','return') or length(coalesce(note,''))>5000
    or (p_result='return' and note is null) then
    raise exception 'Informe o resultado e descreva as correções ao devolver.';
  end if;
  if (p_assignment_status,p_comment_type,p_workflow_state) is distinct from
    (case when p_result='approve' then 'completed' else 'rejected' end,
     case when p_result='approve' then 'comment' else 'question' end,
     case when p_result='approve' then 'in_progress' else 'changes_requested' end)
    or p_message is distinct from
      (case when p_result='approve' then 'Teste aprovado.' else 'Teste com correções necessárias.' end)
      || coalesce(E'\n'||note,'') then
    raise exception 'Resultado de teste incompatível com a transição.';
  end if;
  if p_return_to is distinct from round.from_user_id or nullif(p_origin_stage,'') is null
    or p_origin_stage is distinct from task.custom_fields->'testing'->>'development' then
    raise exception 'O responsável ou a etapa de retorno mudou. Atualize a página.';
  end if;
  perform 1 from public.profiles where id=p_return_to and is_active for share;
  if not found then raise exception 'O responsável anterior está indisponível; procure o gestor do projeto.'; end if;

  select * into parent from public.task_assignments where id=p_previous_assignment
    and task_id=p_task and to_user_id=p_return_to and id<>p_round for share;
  if not found or (round.return_to_assignment_id is not null and round.return_to_assignment_id<>parent.id)
    or (round.return_to_assignment_id is null and (
      parent.status <> 'completed' or parent.created_at>round.created_at
      or exists(select 1 from public.task_assignments newer
        where newer.task_id=p_task and newer.to_user_id=p_return_to and newer.status='completed'
          and newer.created_at<=round.created_at and newer.id<>p_round
          and (newer.created_at,coalesce(newer.completed_at,'-infinity'::timestamptz),newer.id)
            >(parent.created_at,coalesce(parent.completed_at,'-infinity'::timestamptz),parent.id)))) then
    raise exception 'A etapa anterior mudou. Atualize a página.';
  end if;

  update public.tasks set custom_fields=custom_fields-'testing' where id=p_task;
  update public.task_assignments set status=p_assignment_status,response_note=p_message,
    completed_at=now(),updated_at=now() where id=p_round;
  insert into public.task_comments(task_id,user_id,content,message_type,created_at)
    values(p_task,actor,p_message,p_comment_type,now());
  insert into public.task_assignments(task_id,from_user_id,to_user_id,assigned_by,stage,status,notes,
    due_date,estimated_minutes,return_to_assignment_id)
    values(p_task,parent.from_user_id,p_return_to,actor,p_origin_stage,'accepted',p_message,
      task.due_date,task.estimated_minutes,parent.return_to_assignment_id) returning id into next_id;
  update public.tasks set status=p_origin_stage,assigned_to=p_return_to,workflow_state=p_workflow_state where id=p_task;
  insert into public.activity_log(task_id,board_id,user_id,action,details)
    values(p_task,task.board_id,actor,'test_finished',jsonb_build_object('result',p_result,'note',note,
      'assignment_id',p_round,'next_assignment_id',next_id,'returned_to',p_return_to));
end $$;

revoke all on function public.persist_task_handoff_plan(uuid,bigint,text,uuid,text,timestamptz,integer,text,text,uuid,text),
  public.persist_task_test_return_plan(uuid,uuid,bigint,text,text,text,text,text,text,uuid,text,uuid) from public,anon,authenticated;
grant execute on function public.persist_task_handoff_plan(uuid,bigint,text,uuid,text,timestamptz,integer,text,text,uuid,text),
  public.persist_task_test_return_plan(uuid,uuid,bigint,text,text,text,text,text,text,uuid,text,uuid) to authenticated;
