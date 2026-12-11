begin;
-- Encerrar uma rodada registra o resultado e devolve a atividade aberta à pessoa
-- que a enviou, preservando a cadeia anterior em uma única transação.
create or replace function public.finish_task_test(p_task uuid,p_round uuid,p_result text,p_note text)
returns void language plpgsql security definer set search_path='' as $$
declare
  task public.tasks; round public.task_assignments; parent public.task_assignments;
  note text := nullif(btrim(p_note),''); parent_id uuid; next_assignment uuid; message text;
begin
  select * into strict task from public.tasks where id=p_task and archived_at is null for update;
  select * into strict round from public.task_assignments where id=p_round and task_id=p_task for update;
  if auth.uid() is null or auth.uid() is distinct from task.assigned_to or auth.uid() is distinct from round.to_user_id
    or task.custom_fields->'testing'->>'assignment' is distinct from p_round::text or round.status <> 'accepted' then
    raise exception 'Somente o testador responsável pode encerrar a rodada.';
  end if;
  if p_result is null or p_result not in ('approve','return') or length(coalesce(note,''))>5000 or (p_result='return' and note is null) then
    raise exception 'Informe o resultado e descreva as correções ao devolver.';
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
  message:=case when p_result='approve' then 'Teste aprovado.' else 'Teste com correções necessárias.' end;
  if note is not null then message:=message || E'\n' || note; end if;
  update public.tasks set custom_fields=custom_fields-'testing' where id=p_task;
  update public.task_assignments set status=case when p_result='approve' then 'completed' else 'rejected' end,
    response_note=message,completed_at=now(),updated_at=now() where id=p_round;
  insert into public.task_comments(task_id,user_id,content,message_type,created_at)
    values(p_task,auth.uid(),message,case when p_result='approve' then 'comment' else 'question' end,now());
  insert into public.task_assignments(task_id,from_user_id,to_user_id,assigned_by,stage,status,notes,due_date,estimated_minutes,return_to_assignment_id)
    values(p_task,parent.from_user_id,round.from_user_id,auth.uid(),task.custom_fields->'testing'->>'development',
      'accepted',message,task.due_date,task.estimated_minutes,parent.return_to_assignment_id) returning id into next_assignment;
  update public.tasks set status=task.custom_fields->'testing'->>'development',assigned_to=round.from_user_id,
    workflow_state=case when p_result='return' then 'changes_requested' else 'in_progress' end where id=p_task;
  insert into public.activity_log(task_id,board_id,user_id,action,details)
    values(p_task,task.board_id,auth.uid(),'test_finished',jsonb_build_object('result',p_result,'note',note,'assignment_id',p_round,'next_assignment_id',next_assignment,'returned_to',round.from_user_id));
end $$;
revoke all on function public.finish_task_test(uuid,uuid,text,text) from public,anon;
grant execute on function public.finish_task_test(uuid,uuid,text,text) to authenticated;
notify pgrst,'reload schema';
commit;
