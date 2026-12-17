-- Routine activities have an inbox owned by their creator and use ordinary board RLS.
alter table public.boards add column if not exists activity_inbox boolean not null default false;
create unique index if not exists boards_active_activity_inbox on public.boards(owner_id)
where activity_inbox and status = 'active';

create or replace function public.create_grid_activity(p_title text, p_team text, p_month text, p_board uuid,p_mine boolean)
returns uuid language plpgsql security invoker set search_path='' as $$
declare
  actor uuid := auth.uid();
  destination public.boards%rowtype;
  task_id uuid := gen_random_uuid();
begin
  if p_team is not null and not exists(select from public.teams where id=p_team::uuid) then raise exception 'Equipe inválida'; end if;
  if p_month is not null and p_month !~ '^[0-9]{4}-(0[1-9]|1[0-2])$' then raise exception 'Competência inválida'; end if;
  if p_board is null then
    perform pg_advisory_xact_lock(hashtextextended(actor::text, 0));
    select * into destination from public.boards where owner_id=actor and activity_inbox and status='active';
    if not found then
      insert into public.boards(name,owner_id,activity_inbox) values ('Atividades gerais',actor,true) returning * into destination;
    end if;
  else
    select * into strict destination from public.boards where id=p_board and status='active';
  end if;
  perform public.create_task_atomic(task_id,destination.id,p_title,null,destination.settings->0->>'id','medium',
    null,null,case when p_mine then actor end,actor,actor,case when p_mine then 'inbox' else 'waiting_external' end,null,p_month,0,null,'{}'::uuid[]);
  if p_team is not null then
    update public.tasks set custom_fields=custom_fields || jsonb_build_object('activity_team',p_team) where id=task_id;
    if not found then raise exception 'Não foi possível definir a equipe'; end if;
  end if;
  return task_id;
end $$;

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
    when 'start' then update public.tasks set start_date=p_value::date where id=p_id;
    when 'end' then update public.tasks set due_date=p_value::date where id=p_id;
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
revoke all on function public.create_grid_activity(text,text,text,uuid,boolean), public.edit_grid_activity(uuid,bigint,text,text) from public,anon;
grant execute on function public.create_grid_activity(text,text,text,uuid,boolean), public.edit_grid_activity(uuid,bigint,text,text) to authenticated;
