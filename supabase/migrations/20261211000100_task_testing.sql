create function private.guard_task_test()
returns trigger language plpgsql set search_path='' as $$
begin
  if current_user in ('authenticated','anon') and
     (new.custom_fields->'testing' is distinct from
       case when tg_op='UPDATE' then old.custom_fields->'testing' end) then
    raise exception 'Use as ações de teste para alterar a rodada.';
  end if;
  if tg_op='UPDATE' and old.custom_fields ? 'testing' and new.custom_fields ? 'testing' and
     (new.status is distinct from old.status or new.assigned_to is distinct from old.assigned_to
      or new.archived_at is distinct from old.archived_at) then
    raise exception 'O testador precisa aprovar ou devolver a atividade antes de alterar a etapa ou o responsável.';
  end if;
  return new;
end $$;

create trigger guard_task_test before insert or update on public.tasks
for each row execute function private.guard_task_test();

create function private.guard_test_assignment()
returns trigger language plpgsql security definer set search_path='' as $$
begin
  if exists(select from public.tasks where id=old.task_id and custom_fields->'testing'->>'assignment' = old.id::text)
     and (tg_op='DELETE' or
       (to_jsonb(new) - array['status','accepted_at','response_note','updated_at']) is distinct from
       (to_jsonb(old) - array['status','accepted_at','response_note','updated_at'])
       or (new.status is distinct from old.status and (old.status <> 'pending' or new.status <> 'accepted'))) then
    raise exception 'Encerre a rodada pela ação de aprovação ou devolução de teste.';
  end if;
  if tg_op='DELETE' then return old; end if;
  return new;
end $$;
create trigger guard_test_assignment before update or delete on public.task_assignments
for each row execute function private.guard_test_assignment();

create function public.start_task_test(p_task uuid,p_tester uuid,p_stage text,p_note text)
returns void language plpgsql security definer set search_path='' as $$
declare
  task public.tasks;
  round_id uuid;
  actor uuid := auth.uid();
begin
  select * into strict task from public.tasks where id=p_task and archived_at is null for update;
  if actor is null or task.assigned_to is distinct from actor or not private.can_edit_task(p_task)
    or p_tester is null or p_tester=actor or task.status='done' or p_stage in (task.status,'done')
    or task.custom_fields ? 'testing' then
    raise exception 'Selecione outra pessoa e uma etapa de teste diferente da etapa atual.';
  end if;
  round_id:=public.handoff_task(p_task,p_tester,p_stage,null,0,p_note);
  update public.tasks set custom_fields=custom_fields || jsonb_build_object('testing',
    jsonb_build_object('assignment',round_id,'development',task.status)) where id=p_task;
end $$;

create function public.finish_task_test(p_task uuid,p_round uuid,p_result text,p_note text)
returns void language plpgsql security definer set search_path='' as $$
declare
  task public.tasks;
  round public.task_assignments;
begin
  select * into strict task from public.tasks where id=p_task and archived_at is null for update;
  select * into strict round from public.task_assignments where id=p_round and task_id=p_task for update;
  if auth.uid() is null or auth.uid() is distinct from task.assigned_to or auth.uid() is distinct from round.to_user_id
    or task.custom_fields->'testing'->>'assignment' is distinct from p_round::text
    or round.status <> 'accepted' then
    raise exception 'Somente o testador que aceitou a rodada pode encerrá-la.';
  end if;
  if p_result is null or p_result not in ('approve','return') or
    (p_result='return' and (nullif(btrim(p_note),'') is null or length(p_note)>5000)) then
    raise exception 'Informe o resultado e descreva as correções ao devolver.';
  end if;
  update public.tasks set custom_fields=custom_fields-'testing' where id=p_task;
  if p_result='approve' then
    perform public.respond_task_assignment(p_round,'complete',p_note);
  else
    perform public.respond_task_assignment(p_round,'reject',p_note);
    update public.tasks set status=task.custom_fields->'testing'->>'development' where id=p_task;
    update public.task_assignments set stage=task.custom_fields->'testing'->>'development'
      where task_id=p_task and status='pending' and to_user_id=round.from_user_id;
  end if;
end $$;

revoke all on function public.start_task_test(uuid,uuid,text,text), public.finish_task_test(uuid,uuid,text,text) from public,anon;
grant execute on function public.start_task_test(uuid,uuid,text,text), public.finish_task_test(uuid,uuid,text,text) to authenticated;
