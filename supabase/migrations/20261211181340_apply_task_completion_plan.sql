begin;
-- Aplica o plano produzido no C#. O banco verifica autorização, concorrência e
-- coerência do plano antes de trocar atribuição e responsável na mesma transação.
create function public.apply_task_completion_plan(
 p_assignment_id uuid,p_mode text,p_expected_task_version bigint,
 p_return_to uuid,p_parent_assignment_id uuid,p_previous_sender uuid,p_previous_assignment_id uuid,p_note text)
returns boolean language plpgsql security definer set search_path='' as $$
declare a public.task_assignments%rowtype; t public.tasks%rowtype; parent public.task_assignments%rowtype; actual_parent uuid; result_assignment uuid;
begin
 if auth.uid() is null then raise exception 'Sessão necessária.'; end if;
 select * into a from public.task_assignments where id=p_assignment_id for update;
 if a.id is null then raise exception 'Atribuição não encontrada'; end if;
 if a.to_user_id is distinct from auth.uid() and not public.can_manage_user(a.to_user_id) then raise exception 'Sem permissão'; end if;
 if a.status<>'accepted' then raise exception 'Esta atribuição já foi encerrada'; end if;
 select * into t from public.tasks where id=a.task_id and archived_at is null for update;
 if t.id is null or t.status='done' or t.assigned_to is distinct from a.to_user_id then raise exception 'A atribuição não é mais a etapa atual'; end if;
 if p_expected_task_version is null or t.row_version is distinct from p_expected_task_version then raise exception 'A atividade foi alterada; atualize a página e tente novamente.'; end if;
 if t.custom_fields ? 'testing' then raise exception 'Encerre a rodada pela ação de teste.'; end if;
 if p_mode='finish' then
  if (a.from_user_id is not null and a.from_user_id<>a.to_user_id) or p_return_to is not null or p_parent_assignment_id is not null or p_previous_sender is not null or p_previous_assignment_id is not null then raise exception 'Plano incompatível com a atribuição atual.'; end if;
  return private.respond_task_assignment_internal(p_assignment_id,'complete',p_note);
 end if;
 if p_mode is distinct from 'return' or a.from_user_id is null or a.from_user_id=a.to_user_id or p_return_to is distinct from a.from_user_id then raise exception 'Plano incompatível com a atribuição atual.'; end if;
 if not exists(select 1 from public.profiles p where p.id=p_return_to and p.is_active) then raise exception 'A pessoa que enviou a etapa está inativa; transfira a atividade para outro responsável.'; end if;
 actual_parent:=coalesce(a.return_to_assignment_id,(select old.id from public.task_assignments old where old.task_id=a.task_id and old.to_user_id=a.from_user_id and old.status='completed' and old.created_at<=a.created_at and old.id<>a.id order by old.created_at desc,old.completed_at desc nulls last,old.id desc limit 1));
 if actual_parent is distinct from p_parent_assignment_id or actual_parent is null then raise exception 'A etapa anterior foi alterada ou não pôde ser localizada; atualize a página.'; end if;
 select * into parent from public.task_assignments where id=actual_parent and task_id=a.task_id and to_user_id=a.from_user_id;
 if parent.id is null or parent.from_user_id is distinct from p_previous_sender or parent.return_to_assignment_id is distinct from p_previous_assignment_id then raise exception 'A etapa anterior foi alterada; atualize a página.'; end if;
 update public.task_assignments set status='completed',completed_at=now(),response_note=nullif(btrim(p_note),''),updated_at=now() where id=a.id;
 insert into public.task_assignments(task_id,from_user_id,to_user_id,assigned_by,stage,status,notes,due_date,estimated_minutes,return_to_assignment_id)
 values(a.task_id,p_previous_sender,p_return_to,auth.uid(),t.status,'accepted',nullif(btrim(p_note),''),t.due_date,t.estimated_minutes,p_previous_assignment_id) returning id into result_assignment;
 update public.tasks set assigned_to=p_return_to,workflow_state='in_progress' where id=a.task_id;
 insert into public.activity_log(task_id,board_id,user_id,action,details) values(a.task_id,t.board_id,auth.uid(),'assignment_complete',jsonb_build_object('assignment_id',a.id,'returned_to',p_return_to,'next_assignment_id',result_assignment,'note',p_note));
 return true;
end $$;
revoke all on function public.apply_task_completion_plan(uuid,text,bigint,uuid,uuid,uuid,uuid,text) from public,anon;
grant execute on function public.apply_task_completion_plan(uuid,text,bigint,uuid,uuid,uuid,uuid,text) to authenticated;
notify pgrst,'reload schema';
commit;
