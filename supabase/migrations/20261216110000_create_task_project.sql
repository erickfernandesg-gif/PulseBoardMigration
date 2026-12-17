-- Cria a demanda e sua classificação na mesma transação da sessão.
create or replace function public.create_task_with_project(
 p_task_id uuid,p_board_id uuid,p_title text,p_description text,p_status text,p_priority text,
 p_start_date timestamptz,p_due_date timestamptz,p_assigned_to uuid,p_accountable_owner_id uuid,
 p_created_by uuid,p_workflow_state text,p_client_id uuid,p_target_month text,p_estimated_minutes integer,
 p_parent_task_id uuid,p_collaborator_ids uuid[],p_activity_project text)
returns uuid language plpgsql security invoker set search_path='' as $$
begin
 if p_activity_project is not null and p_activity_project not in
   ('Advanced','Mensal','Orçamentos','Projeto Advanced','Projeto Escopo','Refatoração','Suporte','Metas','Melhoria','Ajuste')
 then raise exception 'Projeto inválido'; end if;
 perform public.create_task_atomic(p_task_id,p_board_id,p_title,p_description,p_status,p_priority,
   p_start_date,p_due_date,p_assigned_to,p_accountable_owner_id,p_created_by,p_workflow_state,p_client_id,
   p_target_month,p_estimated_minutes,p_parent_task_id,p_collaborator_ids);
 if p_activity_project is not null then
   update public.tasks set custom_fields=coalesce(custom_fields,'{}'::jsonb) ||
     jsonb_build_object('activity_project',p_activity_project) where id=p_task_id;
 end if;
 return p_task_id;
end $$;
revoke all on function public.create_task_with_project(uuid,uuid,text,text,text,text,timestamptz,timestamptz,uuid,uuid,uuid,text,uuid,text,integer,uuid,uuid[],text) from public,anon;
grant execute on function public.create_task_with_project(uuid,uuid,text,text,text,text,timestamptz,timestamptz,uuid,uuid,uuid,text,uuid,text,integer,uuid,uuid[],text) to authenticated;
