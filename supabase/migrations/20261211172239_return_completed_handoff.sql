begin;

-- A pilha de repasses liga a etapa recebida à atribuição anterior da mesma
-- pessoa. O vínculo é necessário para vários repasses encadeados.
alter table public.task_assignments add column return_to_assignment_id uuid references public.task_assignments(id) on delete set null;

create function private.guard_assignment_return_link() returns trigger
language plpgsql set search_path='' as $$
begin
 if current_user in ('authenticated','anon') and
   ((tg_op='INSERT' and new.return_to_assignment_id is not null) or
    (tg_op='UPDATE' and new.return_to_assignment_id is distinct from old.return_to_assignment_id)) then
   raise exception 'O vínculo da etapa anterior é gerenciado pelo sistema.';
 end if;
 return new;
end $$;
create trigger guard_assignment_return_link before insert or update on public.task_assignments
for each row execute function private.guard_assignment_return_link();

-- Registra qual atribuição aberta foi encerrada pela transferência.
do $$ declare d text; begin
 d:=pg_get_functiondef('public.handoff_task(uuid,uuid,text,timestamptz,integer,text,text,boolean,uuid)'::regprocedure);
 if position('declare current_task public.tasks%rowtype; assignment_id uuid;' in d)=0
 or position('  update public.task_assignments set status=''completed''' in d)=0
 or position('  returning id into assignment_id;' in d)=0 then
  raise exception 'Definição inesperada de handoff_task';
 end if;
 d:=replace(d,'declare current_task public.tasks%rowtype; assignment_id uuid;',
 'declare current_task public.tasks%rowtype; assignment_id uuid; prior_assignment uuid;');
 d:=replace(d,'  update public.task_assignments set status=''completed''',
 E'  select id into prior_assignment from public.task_assignments where task_id=p_task_id and to_user_id=current_task.assigned_to and status in (''pending'',''accepted'') order by created_at desc,id desc limit 1;\n  update public.task_assignments set status=''completed''');
 d:=replace(d,'  returning id into assignment_id;',E'  returning id into assignment_id;\n  update public.task_assignments set return_to_assignment_id=prior_assignment where id=assignment_id;');
 execute d;
end $$;

create or replace function public.respond_task_assignment(p_assignment_id uuid,p_action text,p_note text default null)
returns boolean language plpgsql security definer set search_path='' as $$
declare a public.task_assignments%rowtype; t public.tasks%rowtype; previous_assignment uuid; previous_sender uuid; result_assignment uuid;
begin
 if auth.uid() is null then raise exception 'Sessão necessária.'; end if;
 if p_action is distinct from 'complete' then raise exception 'A ação de aceite ou recusa foi removida.'; end if;
 select * into a from public.task_assignments where id=p_assignment_id for update;
 if a.id is null then raise exception 'Atribuição não encontrada'; end if;
 if a.to_user_id is distinct from auth.uid() and not public.can_manage_user(a.to_user_id) then raise exception 'Sem permissão'; end if;
 if a.status <> 'accepted' then raise exception 'Esta atribuição já foi encerrada'; end if;
 select * into t from public.tasks where id=a.task_id and archived_at is null for update;
 if t.id is null or t.status='done' or t.assigned_to is distinct from a.to_user_id then raise exception 'A atribuição não é mais a etapa atual'; end if;
 if t.custom_fields ? 'testing' then raise exception 'Encerre a rodada pela ação de teste.'; end if;
 if a.from_user_id is null or a.from_user_id=a.to_user_id then
  return private.respond_task_assignment_internal(p_assignment_id,p_action,p_note);
 end if;
 if not exists(select 1 from public.profiles p where p.id=a.from_user_id and p.is_active) then
  raise exception 'A pessoa que enviou a etapa está inativa; transfira a atividade para outro responsável.';
 end if;
 -- O vínculo legado pode não existir em atribuições criadas antes da migração.
 select x.return_to_assignment_id,x.from_user_id into previous_assignment,previous_sender from public.task_assignments x
 where x.id=coalesce(a.return_to_assignment_id,(select old.id from public.task_assignments old
   where old.task_id=a.task_id and old.to_user_id=a.from_user_id and old.status='completed'
     and old.created_at<=a.created_at and old.id<>a.id order by old.created_at desc,old.completed_at desc nulls last,old.id desc limit 1))
 and x.task_id=a.task_id and x.to_user_id=a.from_user_id;
 update public.task_assignments set status='completed',completed_at=now(),response_note=nullif(btrim(p_note),''),updated_at=now() where id=a.id;
 -- A atribuição retomada herda o remetente anterior, preservando repasses em cadeia.
 insert into public.task_assignments(task_id,from_user_id,to_user_id,assigned_by,stage,status,notes,due_date,estimated_minutes,return_to_assignment_id)
 values(a.task_id,previous_sender,
   a.from_user_id,auth.uid(),t.status,'accepted',nullif(btrim(p_note),''),t.due_date,t.estimated_minutes,previous_assignment)
 returning id into result_assignment;
 update public.tasks set assigned_to=a.from_user_id,workflow_state='in_progress' where id=a.task_id;
 insert into public.activity_log(task_id,board_id,user_id,action,details)
 values(a.task_id,t.board_id,auth.uid(),'assignment_complete',jsonb_build_object('assignment_id',a.id,'returned_to',a.from_user_id,'next_assignment_id',result_assignment,'note',p_note));
 return true;
end $$;
revoke all on function public.respond_task_assignment(uuid,text,text) from public,anon;
grant execute on function public.respond_task_assignment(uuid,text,text) to authenticated;

-- A aprovação de teste encerra a atividade, sem usar a conclusão de repasse.
do $$ declare d text; needle text:='public.respond_task_assignment(p_round,''complete'',p_note)'; begin
 d:=pg_get_functiondef('public.finish_task_test(uuid,uuid,text,text)'::regprocedure);
 if position(needle in d)=0 then raise exception 'Definição inesperada de finish_task_test'; end if;
 execute replace(d,needle,'private.respond_task_assignment_internal(p_round,''complete'',p_note)');
end $$;
notify pgrst,'reload schema';
commit;
