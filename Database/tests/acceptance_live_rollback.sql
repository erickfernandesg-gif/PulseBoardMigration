begin;
select set_config('pbtest.admin',(select id::text from public.profiles where role='admin' and is_active order by id limit 1),true);
select set_config('pbtest.executor',(select id::text from public.profiles where role='user' and is_active order by id limit 1),true);
select set_config('pbtest.tester',(select id::text from public.profiles where role='user' and is_active and id::text<>current_setting('pbtest.executor') order by id limit 1),true);
select set_config('pbtest.outsider',(select id::text from public.profiles where role='user' and is_active and id::text not in (current_setting('pbtest.executor'),current_setting('pbtest.tester')) order by id limit 1),true);
select set_config('request.jwt.claims',jsonb_build_object('sub',current_setting('pbtest.admin'),'role','authenticated')::text,true);
do $$ declare b uuid; t uuid; begin
 if current_setting('pbtest.admin',true) is null or current_setting('pbtest.executor',true) is null or current_setting('pbtest.tester',true) is null or current_setting('pbtest.outsider',true) is null then raise exception 'São necessários administrador e três usuários ativos'; end if;
 insert into public.boards(name,owner_id,settings) values('TESTE TRANSACIONAL - ROLLBACK',current_setting('pbtest.admin')::uuid,
 '[{"id":"todo","title":"A fazer"},{"id":"testing","title":"Teste"},{"id":"done","title":"Concluído"}]') returning id into b;
 insert into public.tasks(board_id,title,status,assigned_to,created_by,accountable_owner_id) values(b,'TESTE TRANSACIONAL - ROLLBACK','todo',current_setting('pbtest.executor')::uuid,current_setting('pbtest.admin')::uuid,current_setting('pbtest.admin')::uuid) returning id into t;
 perform set_config('pbtest.board',b::text,true); perform set_config('pbtest.task',t::text,true);
 if not exists(select 1 from public.task_assignments where task_id=t and to_user_id=current_setting('pbtest.executor')::uuid and status='accepted') then raise exception 'Atribuição não está ativa diretamente'; end if;
end $$;
select set_config('request.jwt.claims',jsonb_build_object('sub',current_setting('pbtest.outsider'),'role','authenticated')::text,true);
set local role authenticated;
do $$ begin if exists(select 1 from public.tasks where id=current_setting('pbtest.task')::uuid) then raise exception 'RLS permitiu leitura fora do escopo'; end if; end $$;
reset role;
select set_config('request.jwt.claims',jsonb_build_object('sub',current_setting('pbtest.executor'),'role','authenticated')::text,true);
set local role authenticated;
do $$ declare denied boolean:=false; begin
 if not exists(select 1 from public.tasks where id=current_setting('pbtest.task')::uuid) then raise exception 'Executor sem acesso'; end if;
 begin perform public.respond_task_assignment((select id from public.task_assignments where task_id=current_setting('pbtest.task')::uuid and to_user_id=auth.uid() and status='accepted'),'accept',null); exception when others then if position('removida' in sqlerrm)>0 then denied:=true; else raise; end if; end;
 if not denied then raise exception 'Aceite antigo ainda é permitido'; end if;
 perform public.start_task_test(current_setting('pbtest.task')::uuid,current_setting('pbtest.tester')::uuid,'testing','Primeira rodada');
end $$;
reset role;
select set_config('pbtest.round',(select custom_fields->'testing'->>'assignment' from public.tasks where id=current_setting('pbtest.task')::uuid),true);
select set_config('request.jwt.claims',jsonb_build_object('sub',current_setting('pbtest.outsider'),'role','authenticated')::text,true);
set local role authenticated;
do $$ declare denied boolean:=false; begin
 begin perform public.finish_task_test(current_setting('pbtest.task')::uuid,current_setting('pbtest.round')::uuid,'approve',null); exception when others then denied:=true; end;
 if not denied then raise exception 'Terceiro encerrou teste'; end if;
end $$;
reset role;
select set_config('request.jwt.claims',jsonb_build_object('sub',current_setting('pbtest.tester'),'role','authenticated')::text,true);
set local role authenticated;
do $$ declare denied boolean:=false; begin
 begin perform public.finish_task_test(current_setting('pbtest.task')::uuid,current_setting('pbtest.round')::uuid,'return',''); exception when others then denied:=true; end;
 if not denied then raise exception 'Devolução sem correção permitida'; end if;
 perform public.finish_task_test(current_setting('pbtest.task')::uuid,current_setting('pbtest.round')::uuid,'return','Correção fictícia');
end $$;
reset role;
do $$ begin if not exists(select 1 from public.tasks where id=current_setting('pbtest.task')::uuid and assigned_to=current_setting('pbtest.executor')::uuid and status='todo' and workflow_state='changes_requested' and not (custom_fields ? 'testing')) then raise exception 'Devolução não restaurou executor e etapa'; end if; end $$;
select set_config('request.jwt.claims',jsonb_build_object('sub',current_setting('pbtest.executor'),'role','authenticated')::text,true);
set local role authenticated;
select public.start_task_test(current_setting('pbtest.task')::uuid,current_setting('pbtest.tester')::uuid,'testing','Reteste');
reset role;
select set_config('pbtest.round',(select custom_fields->'testing'->>'assignment' from public.tasks where id=current_setting('pbtest.task')::uuid),true);
select set_config('request.jwt.claims',jsonb_build_object('sub',current_setting('pbtest.tester'),'role','authenticated')::text,true);
set local role authenticated;
select public.finish_task_test(current_setting('pbtest.task')::uuid,current_setting('pbtest.round')::uuid,'approve',null);
reset role;
do $$ begin if not exists(select 1 from public.tasks where id=current_setting('pbtest.task')::uuid and status='todo' and assigned_to=current_setting('pbtest.executor')::uuid and workflow_state='in_progress' and not (custom_fields ? 'testing')) then raise exception 'Teste OK não devolveu a atividade aberta'; end if;
 if not exists(select 1 from public.task_comments where task_id=current_setting('pbtest.task')::uuid and content like 'Teste aprovado.%') then raise exception 'Resultado não ficou registrado'; end if;
end $$;
select 'PASS atribuição direta, RLS, teste, correções, reteste e retorno aberto com OK' as resultado;
rollback;
