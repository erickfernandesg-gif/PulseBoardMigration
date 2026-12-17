create or replace function public.edit_grid_activity(p_id uuid,p_version bigint,p_field text,p_value text)
returns bigint language plpgsql security invoker set search_path='' as $$
declare current_version bigint;
begin
  select row_version into current_version from public.tasks where id=p_id and archived_at is null for update;
  if not found or not private.can_edit_task(p_id) then raise exception 'Atividade indisponível para edição'; end if;
  if current_version is distinct from p_version then raise exception 'Atividade alterada. Atualize a página.'; end if;
  case p_field
    when 'title' then update public.tasks set title=p_value where id=p_id;
    when 'status' then perform public.move_task_atomic(p_id,p_value,0);
    when 'responsible' then update public.tasks set assigned_to=p_value::uuid where id=p_id;
    when 'client' then update public.tasks set client_id=p_value::uuid where id=p_id;
    when 'start' then update public.tasks set start_date=(p_value::date::timestamp at time zone 'America/Sao_Paulo') where id=p_id;
    when 'end' then update public.tasks set due_date=(p_value::date::timestamp at time zone 'America/Sao_Paulo') where id=p_id;
    when 'project' then
      if p_value is not null and p_value not in ('Advanced','Mensal','Orçamentos','Projeto Advanced','Projeto Escopo','Refatoração','Suporte','Metas','Melhoria','Ajuste') then raise exception 'Projeto inválido'; end if;
      update public.tasks set custom_fields=custom_fields || jsonb_build_object('activity_project',p_value) where id=p_id;
    when 'team' then
      if p_value is not null and not exists(select from public.teams where id=p_value::uuid) then raise exception 'Equipe inválida'; end if;
      update public.tasks set custom_fields=custom_fields || jsonb_build_object('activity_team',p_value) where id=p_id;
    else raise exception 'Campo inválido';
  end case;
  select row_version into strict current_version from public.tasks where id=p_id;
  return current_version;
end $$;
