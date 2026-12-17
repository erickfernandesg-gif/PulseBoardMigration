-- Retira apenas pré-requisitos entre atividades do mesmo projeto. A cópia
-- administrativa mantém todos os campos originais sem expô-los pela Data API.
lock table public.task_dependencies in share row exclusive mode;

create table if not exists private.retired_internal_task_dependencies (
  id uuid primary key,
  task_id uuid not null,
  depends_on_task_id uuid not null,
  dependency_type varchar(30) not null,
  created_at timestamptz not null,
  retired_at timestamptz not null default now()
);
alter table private.retired_internal_task_dependencies enable row level security;
revoke all on private.retired_internal_task_dependencies from public, anon, authenticated;

with retired as (
  delete from public.task_dependencies d
  using public.tasks target, public.tasks prerequisite
  where target.id = d.task_id and prerequisite.id = d.depends_on_task_id
    and target.board_id = prerequisite.board_id
  returning d.id, d.task_id, d.depends_on_task_id, d.dependency_type, d.created_at
)
insert into private.retired_internal_task_dependencies
  (id, task_id, depends_on_task_id, dependency_type, created_at)
select id, task_id, depends_on_task_id, dependency_type, created_at from retired;

-- Protege clientes antigos e acesso direto, inclusive durante publicação.
-- Os vínculos entre projetos continuam sujeitos às permissões existentes.
create or replace function private.reject_internal_task_dependency()
returns trigger language plpgsql security definer set search_path = '' as $$
begin
  if exists (
    select 1 from public.tasks target join public.tasks prerequisite
      on prerequisite.id = new.depends_on_task_id
    where target.id = new.task_id and target.board_id = prerequisite.board_id
  ) then
    raise exception 'Pré-requisitos entre atividades do mesmo projeto foram descontinuados.';
  end if;
  return new;
end $$;
revoke all on function private.reject_internal_task_dependency() from public, anon, authenticated;
drop trigger if exists reject_internal_task_dependency on public.task_dependencies;
create trigger reject_internal_task_dependency
before insert or update of task_id, depends_on_task_id on public.task_dependencies
for each row execute function private.reject_internal_task_dependency();
