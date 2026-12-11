begin;
-- Um cliente autenticado não pode forjar o remetente ou a cadeia do repasse.
create or replace function private.guard_assignment_return_link() returns trigger
language plpgsql set search_path='' as $$
begin
 if current_user in ('authenticated','anon') and
   ((tg_op='INSERT' and (new.return_to_assignment_id is not null or new.from_user_id is not null)) or
    (tg_op='UPDATE' and new.return_to_assignment_id is distinct from old.return_to_assignment_id)) then
   raise exception 'O remetente e o vínculo da etapa anterior são gerenciados pelo sistema.';
 end if;
 return new;
end $$;
-- Para repasses anteriores à migração, exija evidência da atribuição original.
do $$ declare d text; needle text := ' and x.task_id=a.task_id and x.to_user_id=a.from_user_id;'; begin
 d:=pg_get_functiondef('public.respond_task_assignment(uuid,text,text)'::regprocedure);
 if position(needle in d)=0 then raise exception 'Definição inesperada de respond_task_assignment'; end if;
 d:=replace(d,needle,needle || E'\n if not found then raise exception ''Não foi possível localizar a etapa anterior; transfira a atividade ao responsável adequado.''; end if;');
 execute d;
end $$;
notify pgrst,'reload schema';
commit;
