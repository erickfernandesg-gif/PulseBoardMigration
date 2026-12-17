begin;

-- Atribuições passam a estar disponíveis imediatamente. O valor legado "accepted"
-- permanece como estado interno, sem registrar uma decisão de aceite inexistente.
create function private.activate_assignment_on_insert() returns trigger
language plpgsql set search_path='' as $$
begin
  if new.status = 'pending' then new.status := 'accepted'; new.accepted_at := null; end if;
  new.requires_acceptance := false;
  new.acceptance_by := null;
  return new;
end $$;
create trigger activate_assignment_on_insert before insert on public.task_assignments
for each row execute function private.activate_assignment_on_insert();

create function private.guard_removed_assignment_acceptance() returns trigger
language plpgsql set search_path='' as $$
begin
 if current_user in ('authenticated','anon') and
   ((new.status is distinct from old.status and new.status in ('pending','rejected'))
    or new.requires_acceptance or new.acceptance_by is not null) then
   raise exception 'O aceite e a recusa de atribuições foram descontinuados.';
 end if;
 return new;
end $$;
create trigger guard_removed_assignment_acceptance before update on public.task_assignments
for each row execute function private.guard_removed_assignment_acceptance();

create or replace function private.prepare_task_assignment_change() returns trigger
language plpgsql set search_path='' as $$
begin
 if new.assigned_to is distinct from old.assigned_to
 and (new.workflow_state is not distinct from old.workflow_state or new.workflow_state in ('inbox','in_progress','waiting_external')) then
   new.workflow_state := case when new.assigned_to is null then 'waiting_external' else 'in_progress' end;
 end if;
 return new;
end $$;

-- Não ativa mais etapas de validação de entrega; decisões históricas são mantidas.
create or replace function private.activate_task_approval(p_task_id uuid,p_reset boolean default false)
returns void language plpgsql security definer set search_path='' as $$ begin return; end $$;
-- O validador de tarefas também impedia a conclusão quando havia um aprovador
-- legado. Retira apenas essa exigência, preservando checklist e dependências.
do $$ declare definition text; old_check text := E'    if new.acceptance_by is not null and new.accepted_at is null then\n      raise exception ''Esta tarefa precisa passar pela aprovação configurada'';\n    end if;\n'; begin
 definition := pg_get_functiondef('private.validate_task_integrity()'::regprocedure);
 if position(old_check in definition)=0 then raise exception 'Definição inesperada de validate_task_integrity'; end if;
 execute replace(definition,old_check,'');
end $$;
revoke all on function public.add_task_approval_step(uuid,integer,uuid),
 public.delete_task_approval_step(uuid), public.decide_task_approval(uuid,text,text),
 public.activate_task_approval_if_required(uuid), public.review_task(uuid,text,text)
 from public,anon,authenticated;
revoke all on function private.add_task_approval_step_impl(uuid,integer,uuid),
 private.delete_task_approval_step_impl(uuid), private.decide_task_approval_impl(uuid,text,text)
 from public,anon,authenticated;

-- A implementação privada mantém a devolução transacional usada apenas pelo teste.
do $$ declare definition text; begin
 definition := pg_get_functiondef('public.respond_task_assignment(uuid,text,text)'::regprocedure);
 definition := replace(definition, 'FUNCTION public.respond_task_assignment(', 'FUNCTION private.respond_task_assignment_internal(');
 execute definition;
end $$;
revoke all on function private.respond_task_assignment_internal(uuid,text,text) from public,anon,authenticated;
create or replace function public.respond_task_assignment(p_assignment_id uuid,p_action text,p_note text default null)
returns boolean language plpgsql security definer set search_path='' as $$
begin
 if auth.uid() is null then raise exception 'Sessão necessária.'; end if;
 if p_action is distinct from 'complete' then raise exception 'A ação de aceite ou recusa foi removida.'; end if;
 return private.respond_task_assignment_internal(p_assignment_id,p_action,p_note);
end $$;
revoke all on function public.respond_task_assignment(uuid,text,text) from public,anon;
grant execute on function public.respond_task_assignment(uuid,text,text) to authenticated;

-- Handoff antigo não pode recriar validação final mesmo se chamado por cliente antigo.
do $$ declare definition text; begin
 definition := pg_get_functiondef('public.handoff_task(uuid,uuid,text,timestamp with time zone,integer,text,text,boolean,uuid)'::regprocedure);
 if position('  select * into current_task from public.tasks' in definition)=0 then raise exception 'Definição inesperada de handoff_task'; end if;
 definition := replace(definition, '  select * into current_task from public.tasks', E'  p_requires_acceptance := false;\n  p_acceptance_by := null;\n  select * into current_task from public.tasks');
 execute definition;
end $$;

-- A rodada é encerrada só pelo testador, usando a devolução interna da atribuição.
do $$ declare definition text; begin
 definition := pg_get_functiondef('public.finish_task_test(uuid,uuid,text,text)'::regprocedure);
 definition := replace(definition, 'public.respond_task_assignment(p_round,''reject'',p_note)', 'private.respond_task_assignment_internal(p_round,''reject'',p_note)');
 definition := replace(definition, 'status=''pending'' and to_user_id=round.from_user_id', 'status=''accepted'' and to_user_id=round.from_user_id');
 definition := replace(definition, 'Somente o testador que aceitou a rodada pode encerrá-la.', 'Somente o testador responsável pode encerrar a rodada.');
 execute definition;
end $$;

-- Retorna a revisão final legada ao último executor conhecido, sem concluir a tarefa.
-- Insere primeiro a atribuição para que o gatilho da tarefa não crie duplicata.
update public.task_assignments a set status='cancelled',updated_at=now()
from public.tasks t
where t.id=a.task_id and t.workflow_state='waiting_review' and t.acceptance_by is not null
 and t.archived_at is null and t.status<>'done' and not (t.custom_fields ? 'testing')
 and exists(select 1 from public.task_assignments previous where previous.task_id=t.id and previous.status='completed')
 and a.status in ('pending','accepted');
insert into public.task_assignments(task_id,from_user_id,to_user_id,assigned_by,stage,status,notes,due_date,estimated_minutes)
select t.id,t.assigned_to,a.to_user_id,a.assigned_by,t.status,'accepted',
 'Revisão de entrega descontinuada; atividade devolvida ao executor.',t.due_date,t.estimated_minutes
from public.tasks t
join lateral (select x.* from public.task_assignments x where x.task_id=t.id and x.status='completed'
 order by x.completed_at desc nulls last,x.created_at desc limit 1) a on true
where t.workflow_state='waiting_review' and t.acceptance_by is not null and t.archived_at is null
 and t.status<>'done' and not (t.custom_fields ? 'testing')
 and not exists(select 1 from public.task_assignments x where x.task_id=t.id and x.to_user_id=a.to_user_id and x.status in ('pending','accepted'));
update public.tasks t set assigned_to=coalesce((select x.to_user_id from public.task_assignments x
 where x.task_id=t.id and x.status='accepted' order by x.created_at desc limit 1),t.assigned_to),
 workflow_state=case when t.assigned_to is null then 'waiting_external' else 'in_progress' end, acceptance_by=null
where t.workflow_state='waiting_review' and t.acceptance_by is not null and t.archived_at is null
 and t.status<>'done' and not (t.custom_fields ? 'testing');
update public.task_approval_steps set status='cancelled' where status in ('pending','waiting');
update public.tasks set workflow_state=case when assigned_to is null then 'waiting_external' else 'in_progress' end
where workflow_state='waiting_review' and archived_at is null and status<>'done' and not (custom_fields ? 'testing');
update public.task_assignments set status='accepted',requires_acceptance=false,acceptance_by=null,updated_at=now()
where status='pending';
update public.task_assignments set requires_acceptance=false,acceptance_by=null where status='accepted' and requires_acceptance;
update public.tasks set workflow_state='in_progress' where workflow_state='inbox' and assigned_to is not null and archived_at is null and status<>'done';
notify pgrst, 'reload schema';
commit;
