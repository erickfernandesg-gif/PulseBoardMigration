-- A aplicação define o resultado e a apresentação. O banco confere a transição e grava o retorno.
create or replace function public.apply_task_test_result_plan(
  p_task uuid,p_round uuid,p_expected_version bigint,p_result text,p_note text,
  p_message text,p_assignment_status text,p_comment_type text,p_workflow_state text)
returns void language plpgsql security definer set search_path='' as $$
declare
  task public.tasks; round public.task_assignments; parent public.task_assignments;
  note text := nullif(btrim(p_note),''); parent_id uuid; next_assignment uuid;
begin
  select * into strict task from public.tasks where id=p_task and archived_at is null for update;
  select * into strict round from public.task_assignments where id=p_round and task_id=p_task for update;
  if auth.uid() is null or auth.uid() is distinct from task.assigned_to or auth.uid() is distinct from round.to_user_id
    or task.custom_fields->'testing'->>'assignment' is distinct from p_round::text or round.status <> 'accepted' then
    raise exception 'Somente o testador responsável pode encerrar a rodada.';
  end if;
  if task.row_version is distinct from p_expected_version then raise exception 'Atividade alterada. Atualize a página.'; end if;

  if p_result is null or p_result not in ('approve','return') or length(coalesce(note,''))>5000
    or (p_result='return' and note is null) then
    raise exception 'Informe o resultado e descreva as correções ao devolver.';
  end if;
  if (p_assignment_status,p_comment_type,p_workflow_state) is distinct from
    (case when p_result='approve' then 'completed' else 'rejected' end,
     case when p_result='approve' then 'comment' else 'question' end,
     case when p_result='approve' then 'in_progress' else 'changes_requested' end)
    or p_message is distinct from
      (case when p_result='approve' then 'Teste aprovado.' else 'Teste com correções necessárias.' end) ||
      coalesce(E'\n'||note,'') then
    raise exception 'Resultado de teste incompatível com a transição.';
  end if;

  if round.from_user_id is null or not exists(select 1 from public.profiles where id=round.from_user_id and is_active) then
    raise exception 'O responsável anterior está indisponível; procure o gestor do projeto.';
  end if;
  parent_id:=coalesce(round.return_to_assignment_id,(select old.id from public.task_assignments old
    where old.task_id=p_task and old.to_user_id=round.from_user_id and old.status='completed'
      and old.created_at<=round.created_at and old.id<>round.id
    order by old.created_at desc,old.completed_at desc nulls last,old.id desc limit 1));
  select * into parent from public.task_assignments where id=parent_id and task_id=p_task and to_user_id=round.from_user_id;
  if parent.id is null then raise exception 'Não foi possível localizar a etapa anterior; procure o gestor do projeto.'; end if;

  update public.tasks set custom_fields=custom_fields-'testing' where id=p_task;
  update public.task_assignments set status=p_assignment_status,
    response_note=p_message,completed_at=now(),updated_at=now() where id=p_round;
  insert into public.task_comments(task_id,user_id,content,message_type,created_at)
    values(p_task,auth.uid(),p_message,p_comment_type,now());
  insert into public.task_assignments(task_id,from_user_id,to_user_id,assigned_by,stage,status,notes,due_date,estimated_minutes,return_to_assignment_id)
    values(p_task,parent.from_user_id,round.from_user_id,auth.uid(),task.custom_fields->'testing'->>'development',
      'accepted',p_message,task.due_date,task.estimated_minutes,parent.return_to_assignment_id) returning id into next_assignment;
  update public.tasks set status=task.custom_fields->'testing'->>'development',assigned_to=round.from_user_id,
    workflow_state=p_workflow_state where id=p_task;
  insert into public.activity_log(task_id,board_id,user_id,action,details)
    values(p_task,task.board_id,auth.uid(),'test_finished',jsonb_build_object('result',p_result,'note',note,
      'assignment_id',p_round,'next_assignment_id',next_assignment,'returned_to',round.from_user_id));
end $$;
revoke all on function public.apply_task_test_result_plan(uuid,uuid,bigint,text,text,text,text,text,text) from public,anon;
grant execute on function public.apply_task_test_result_plan(uuid,uuid,bigint,text,text,text,text,text,text) to authenticated;

create or replace function private.lock_current_handoff_task(p_id uuid,p_version bigint)
returns void language plpgsql security invoker set search_path='' as $$
declare current_version bigint;
begin
  if (select auth.uid()) is null or not private.can_edit_task(p_id) then
    raise exception 'Sem permissão para transferir esta atividade.' using errcode='42501';
  end if;
  select row_version into current_version from public.tasks where id=p_id for update;
  if not found or current_version is distinct from p_version then
    raise exception 'Atividade alterada. Atualize a página.';
  end if;
end $$;

create or replace function public.apply_task_test_start_plan(p_task uuid,p_version bigint,p_tester uuid,p_stage text,p_note text)
returns void language plpgsql security definer set search_path='' as $$
begin
  perform private.lock_current_handoff_task(p_task,p_version);
  perform public.start_task_test(p_task,p_tester,p_stage,p_note);
end $$;

create or replace function public.apply_task_handoff_plan(p_task_id uuid,p_version bigint,p_to_user_id uuid,
  p_stage text,p_due_date timestamptz,p_estimated_minutes integer,p_notes text,p_acceptance_criteria text)
returns uuid language plpgsql security definer set search_path='' as $$
begin
  perform private.lock_current_handoff_task(p_task_id,p_version);
  return public.handoff_task(p_task_id,p_to_user_id,p_stage,p_due_date,p_estimated_minutes,p_notes,p_acceptance_criteria,false,null);
end $$;
revoke all on function private.lock_current_handoff_task(uuid,bigint),
  public.apply_task_test_start_plan(uuid,bigint,uuid,text,text),
  public.apply_task_handoff_plan(uuid,bigint,uuid,text,timestamptz,integer,text,text) from public,anon,authenticated;
grant execute on function public.apply_task_test_start_plan(uuid,bigint,uuid,text,text),
  public.apply_task_handoff_plan(uuid,bigint,uuid,text,timestamptz,integer,text,text) to authenticated;
