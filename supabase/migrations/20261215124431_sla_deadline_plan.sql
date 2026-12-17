-- O C# calcula o prazo; o banco apenas protege revisão e gravação concorrente.
-- Requer a migração activity_support_sla. Não instale antes de publicar o cliente compatível.
create or replace function private.set_task_sla()
returns trigger language plpgsql security definer set search_path='' as $$
begin
  if tg_op='INSERT' then
    if coalesce(new.sla_minutes,0)>0 and new.sla_due_at is null then
      raise exception 'Informe o prazo de SLA calculado pela aplicação';
    end if;
    if coalesce(new.sla_minutes,0)<=0 then new.sla_due_at:=null; new.sla_level:=null;
    else new.sla_level:='normal'; end if;
    new.sla_revision:=coalesce(new.sla_revision,0)+1;
  elsif new.sla_minutes is distinct from old.sla_minutes then
    if coalesce(new.sla_minutes,0)<=0 then new.sla_due_at:=null; new.sla_level:=null;
    elsif new.sla_due_at is null or new.sla_due_at is not distinct from old.sla_due_at then
      raise exception 'Informe o prazo de SLA calculado pela aplicação';
    else new.sla_level:='normal'; end if;
    new.sla_revision:=old.sla_revision+1;
  end if;
  return new;
end $$;

create or replace function public.apply_sla_deadline_plan(
 p_task_id uuid,p_expected_version bigint,p_minutes integer,p_due_at timestamptz)
returns bigint language plpgsql security invoker set search_path='' as $$
declare current_task public.tasks%rowtype; result_version bigint;
begin
 select * into current_task from public.tasks where id=p_task_id and archived_at is null for update;
 if not found or not private.can_edit_task(p_task_id) then raise exception 'Atividade indisponível para edição'; end if;
 if current_task.row_version is distinct from p_expected_version then raise exception 'Atividade alterada. Atualize a página.' using errcode='40001'; end if;
 if p_minutes is not null and (p_minutes<0 or p_minutes>6000000) then raise exception 'SLA inválido'; end if;
 if coalesce(p_minutes,0)>0 and p_due_at is null then raise exception 'Prazo de SLA ausente'; end if;
 if current_task.sla_minutes is not distinct from p_minutes then return current_task.row_version; end if;
 update public.tasks set sla_minutes=p_minutes,sla_due_at=p_due_at where id=p_task_id
 returning row_version into result_version;
 return result_version;
end $$;
revoke all on function public.apply_sla_deadline_plan(uuid,bigint,integer,timestamptz) from public,anon;
grant execute on function public.apply_sla_deadline_plan(uuid,bigint,integer,timestamptz) to authenticated;

-- Mantém edição de dados, colaboradores e SLA na mesma transação.
create or replace function public.update_task_with_sla_plan(
 p_task_id uuid,p_expected_version bigint,p_title text,p_description text,p_status text,p_priority text,
 p_start_date timestamptz,p_due_date timestamptz,p_assigned_to uuid,p_client_id uuid,p_target_month text,
 p_estimated_minutes integer,p_sla_minutes integer,p_planned_value numeric,p_custom_fields jsonb,
 p_is_blocked boolean,p_blocker_reason text,p_collaborator_ids uuid[],p_sla_due_at timestamptz)
returns uuid language plpgsql security invoker set search_path='' as $$
declare current_sla integer; new_version bigint;
begin
 select sla_minutes into current_sla from public.tasks where id=p_task_id and archived_at is null for update;
 if not found then raise exception 'Atividade indisponível'; end if;
 perform public.update_task_atomic(p_task_id,p_expected_version,p_title,p_description,p_status,p_priority,
   p_start_date,p_due_date,p_assigned_to,p_client_id,p_target_month,p_estimated_minutes,current_sla,
   p_planned_value,p_custom_fields,p_is_blocked,p_blocker_reason,p_collaborator_ids);
 if current_sla is distinct from p_sla_minutes then
   select row_version into strict new_version from public.tasks where id=p_task_id;
   perform public.apply_sla_deadline_plan(p_task_id,new_version,p_sla_minutes,p_sla_due_at);
 end if;
 return p_task_id;
end $$;
revoke all on function public.update_task_with_sla_plan(uuid,bigint,text,text,text,text,timestamptz,timestamptz,uuid,uuid,text,integer,integer,numeric,jsonb,boolean,text,uuid[],timestamptz) from public,anon;
grant execute on function public.update_task_with_sla_plan(uuid,bigint,text,text,text,text,timestamptz,timestamptz,uuid,uuid,text,integer,integer,numeric,jsonb,boolean,text,uuid[],timestamptz) to authenticated;
