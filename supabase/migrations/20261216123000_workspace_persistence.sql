-- Autorizações das operações compartilhadas são decididas no servidor C#.
-- Estas rotinas aceitam apenas chamadas internas e mantêm a gravação atômica.
begin;

create or replace function private.set_workspace_actor(p_actor uuid)
returns void language plpgsql set search_path = '' as $$
begin
  if p_actor is null then raise exception 'Ator da operação ausente.'; end if;
  perform set_config('request.jwt.claim.sub',p_actor::text,true);
  perform set_config('request.jwt.claims',
    (coalesce(nullif(current_setting('request.jwt.claims',true),'')::jsonb,'{}'::jsonb)
      || jsonb_build_object('sub',p_actor::text))::text, true);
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

drop function if exists public.move_task_atomic(uuid,text,integer);
drop function if exists public.archive_task(uuid);
drop function if exists public.restore_task(uuid);
drop function if exists public.permanently_delete_archived_task(uuid);
drop policy if exists boards_delete on public.boards;
drop policy if exists tasks_delete on public.tasks;

create or replace function private.move_task_atomic(p_task_id uuid,p_new_status text,p_position integer)
returns boolean language plpgsql security definer set search_path='' as $$
declare current_task public.tasks%rowtype; target_position integer;
begin
  select * into current_task from public.tasks where id=p_task_id and archived_at is null for update;
  if current_task.id is null then raise exception 'Tarefa não encontrada ou sem permissão'; end if;
  perform 1 from public.tasks where board_id=current_task.board_id and archived_at is null for update;
  target_position:=greatest(0,least(p_position,(select count(*)::integer from public.tasks where board_id=current_task.board_id and status=p_new_status and archived_at is null)));
  if current_task.status=p_new_status then
    if target_position>current_task.position_index then
      update public.tasks set position_index=position_index-1 where board_id=current_task.board_id and status=p_new_status and archived_at is null and position_index>current_task.position_index and position_index<=target_position;
    elsif target_position<current_task.position_index then
      update public.tasks set position_index=position_index+1 where board_id=current_task.board_id and status=p_new_status and archived_at is null and position_index>=target_position and position_index<current_task.position_index;
    end if;
  else
    update public.tasks set position_index=position_index-1 where board_id=current_task.board_id and status=current_task.status and archived_at is null and position_index>current_task.position_index;
    update public.tasks set position_index=position_index+1 where board_id=current_task.board_id and status=p_new_status and archived_at is null and position_index>=target_position;
  end if;
  update public.tasks set status=p_new_status,position_index=target_position,updated_at=now() where id=p_task_id;
  return true;
end $$;

create or replace function public.archive_task(p_actor uuid,p_task_id uuid)
returns boolean
language plpgsql
security definer
set search_path = ''
as $$
declare target public.tasks%rowtype;
begin
  perform private.set_workspace_actor(p_actor);
  select * into target from public.tasks where id=p_task_id for update;
  if target.id is null then
    raise exception 'Sem permissão para arquivar esta tarefa';
  end if;
  if exists(with recursive subtree as (select id from public.tasks where id=p_task_id union all select task.id from public.tasks task join subtree parent on task.parent_task_id=parent.id)
    select 1 from public.task_dependencies dependency join subtree source on source.id=dependency.depends_on_task_id join public.tasks successor on successor.id=dependency.task_id
    where successor.archived_at is null and not exists(select 1 from subtree own where own.id=successor.id)) then
    raise exception 'A tarefa é pré-requisito de outra atividade ativa';
  end if;
  with recursive subtree as (select id from public.tasks where id=p_task_id union all select task.id from public.tasks task join subtree parent on task.parent_task_id=parent.id)
  update public.tasks set archived_at=now(),workflow_state='cancelled',updated_at=now() where id in(select id from subtree);
  update public.task_assignments set status='cancelled',updated_at=now() where task_id=p_task_id and status in('pending','accepted');
  insert into public.activity_log(task_id,board_id,user_id,action,details) values(p_task_id,target.board_id,(select auth.uid()),'task_archived','{}');
  return true;
end $$;

create or replace function public.restore_task(p_actor uuid,p_task_id uuid)
returns boolean language plpgsql security definer set search_path='' as $$
declare target public.tasks%rowtype;
begin
  perform private.set_workspace_actor(p_actor);
  select * into target from public.tasks where id=p_task_id for update;
  if target.id is null then raise exception 'Sem permissão para restaurar esta tarefa'; end if;
  update public.tasks set archived_at=null,workflow_state=case when assigned_to is null then 'waiting_external' else 'inbox' end,
    position_index=(select coalesce(max(t.position_index),-1)+1 from public.tasks t where t.board_id=target.board_id and t.status=target.status and t.archived_at is null),updated_at=now()
  where id=p_task_id;
  return true;
end $$;

create or replace function public.permanently_delete_archived_task(p_actor uuid,p_task_id uuid)
returns boolean
language plpgsql
security definer
set search_path = ''
as $$
declare
  target public.tasks%rowtype;
begin
  perform private.set_workspace_actor(p_actor);
  select * into target from public.tasks where id = p_task_id for update;
  if target.id is null then
    raise exception 'Tarefa não encontrada ou sem permissão.' using errcode = '42501';
  end if;
  if target.archived_at is null then
    raise exception 'Arquive a tarefa antes de excluí-la definitivamente.' using errcode = '22023';
  end if;
  if exists (select 1 from public.time_logs where task_id = p_task_id) then
    raise exception 'Não é possível excluir uma tarefa com apontamentos de horas. Mantenha-a arquivada para preservar o histórico financeiro.' using errcode = '23503';
  end if;
  if exists (select 1 from public.tasks where parent_task_id = p_task_id) then
    raise exception 'Exclua ou restaure as subtarefas antes de excluir esta tarefa definitivamente.' using errcode = '23503';
  end if;
  if exists (
    select 1
    from public.task_dependencies dependency
    join public.tasks successor on successor.id = dependency.task_id
    where dependency.depends_on_task_id = p_task_id
      and successor.archived_at is null
  ) then
    raise exception 'A tarefa ainda é pré-requisito de uma atividade ativa.' using errcode = '23503';
  end if;

  delete from public.activity_log where task_id = p_task_id;
  delete from public.tasks where id = p_task_id;
  return true;
end;
$$;

create or replace function public.move_task_atomic(p_actor uuid,p_task_id uuid,p_new_status text,p_position integer,p_expected_version bigint)
returns bigint language plpgsql security definer set search_path = '' as $$
declare current_version bigint; current_board uuid;
begin
  perform private.set_workspace_actor(p_actor);
  select board_id into current_board from public.tasks where id=p_task_id and archived_at is null;
  if not found then raise exception 'Atividade indisponível para movimentação'; end if;
  perform pg_advisory_xact_lock(hashtextextended(current_board::text,27));
  select row_version into current_version from public.tasks where id=p_task_id and archived_at is null for update;
  if not found then raise exception 'Atividade indisponível para movimentação'; end if;
  if p_expected_version is not null and p_expected_version is distinct from current_version then
    raise exception 'Atividade alterada. Atualize a página.';
  end if;
  perform private.move_task_atomic(p_task_id,p_new_status,p_position);
  select row_version into strict current_version from public.tasks where id=p_task_id;
  return current_version;
end $$;

create or replace function public.persist_workspace_task(
 p_actor uuid,p_task_id uuid,p_board_id uuid,p_title text,p_description text,p_status text,p_priority text,
 p_start_date timestamptz,p_due_date timestamptz,p_assigned_to uuid,p_accountable_owner_id uuid,
 p_created_by uuid,p_workflow_state text,p_client_id uuid,p_target_month text,p_estimated_minutes integer,
 p_parent_task_id uuid,p_collaborator_ids uuid[],p_activity_project text)
returns uuid language plpgsql security definer set search_path = '' as $$
begin
  perform private.set_workspace_actor(p_actor);
  perform public.create_task_atomic(p_task_id,p_board_id,p_title,p_description,p_status,p_priority,
    p_start_date,p_due_date,p_assigned_to,p_accountable_owner_id,p_created_by,p_workflow_state,p_client_id,
    p_target_month,p_estimated_minutes,p_parent_task_id,p_collaborator_ids);
  if p_activity_project is not null then
    update public.tasks set custom_fields=coalesce(custom_fields,'{}'::jsonb) ||
      jsonb_build_object('activity_project',p_activity_project) where id=p_task_id;
  end if;
  return p_task_id;
end $$;

create or replace function public.persist_workspace_grid_task(p_actor uuid,p_title text,p_team text,p_month text,p_board uuid,p_mine boolean)
returns uuid language plpgsql security definer set search_path = '' as $$
begin
  perform private.set_workspace_actor(p_actor);
  return public.create_grid_activity(p_title,p_team,p_month,p_board,p_mine);
end $$;

create or replace function public.persist_workspace_board_deletion(p_actor uuid,p_board_id uuid,p_expected_name text)
returns boolean language plpgsql security definer set search_path = '' as $$
declare target public.boards%rowtype;
begin
  perform private.set_workspace_actor(p_actor);
  select * into target from public.boards where id=p_board_id for update;
  if not found then return false; end if;
  if target.name is distinct from p_expected_name then raise exception 'O projeto foi renomeado. Confirme o nome atual.' using errcode='22023'; end if;
  if exists (
    select 1 from public.task_dependencies d
    join public.tasks prerequisite on prerequisite.id=d.depends_on_task_id
    join public.tasks successor on successor.id=d.task_id
    where prerequisite.board_id=target.id and successor.board_id<>target.id and successor.archived_at is null
  ) then
    raise exception 'O projeto contém tarefas que são pré-requisitos de atividades ativas em outro projeto.' using errcode='23503';
  end if;
  -- O gatilho de tarefas com apontamentos também é executado durante a cascata.
  delete from public.boards where id=target.id;
  return found;
end $$;

revoke all on function private.set_workspace_actor(uuid), private.move_task_atomic(uuid,text,integer)
  from public,anon,authenticated,service_role;

revoke all on function public.move_task_atomic(uuid,uuid,text,integer,bigint),
  public.archive_task(uuid,uuid),
  public.restore_task(uuid,uuid),
  public.permanently_delete_archived_task(uuid,uuid),
  public.persist_workspace_task(uuid,uuid,uuid,text,text,text,text,timestamptz,timestamptz,uuid,uuid,uuid,text,uuid,text,integer,uuid,uuid[],text),
  public.persist_workspace_grid_task(uuid,text,text,text,uuid,boolean),
  public.persist_workspace_board_deletion(uuid,uuid,text) from public,anon,authenticated;
grant execute on function public.move_task_atomic(uuid,uuid,text,integer,bigint),
  public.archive_task(uuid,uuid),
  public.restore_task(uuid,uuid),
  public.permanently_delete_archived_task(uuid,uuid),
  public.persist_workspace_task(uuid,uuid,uuid,text,text,text,text,timestamptz,timestamptz,uuid,uuid,uuid,text,uuid,text,integer,uuid,uuid[],text),
  public.persist_workspace_grid_task(uuid,text,text,text,uuid,boolean),
  public.persist_workspace_board_deletion(uuid,uuid,text) to service_role;

commit;
