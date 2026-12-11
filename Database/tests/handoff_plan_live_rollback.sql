begin;
select set_config('pbtest.owner',(select id::text from public.profiles where role='admin' and is_active order by id limit 1),true);
select set_config('pbtest.one',(select id::text from public.profiles where role='user' and is_active order by id limit 1),true);
select set_config('pbtest.two',(select id::text from public.profiles where role='user' and is_active and id::text<>current_setting('pbtest.one') order by id limit 1),true);
select set_config('request.jwt.claims',jsonb_build_object('sub',current_setting('pbtest.owner'),'role','authenticated')::text,true);
do $$ declare b uuid;t uuid;begin
 insert into public.boards(name,owner_id,settings) values('AUDIT ETAPA ROLLBACK',current_setting('pbtest.owner')::uuid,'[{"id":"todo","title":"A fazer"},{"id":"execution","title":"Execução"},{"id":"done","title":"Concluído"}]') returning id into b;
 insert into public.tasks(board_id,title,status,assigned_to,created_by,accountable_owner_id) values(b,'AUDIT ETAPA ROLLBACK','todo',current_setting('pbtest.owner')::uuid,current_setting('pbtest.owner')::uuid,current_setting('pbtest.owner')::uuid) returning id into t;
 perform set_config('pbtest.task',t::text,true);
end $$;
set local role authenticated;
do $$ declare denied boolean:=false; begin
 begin
  insert into public.task_assignments(task_id,from_user_id,to_user_id,assigned_by,stage,status)
  values(current_setting('pbtest.task')::uuid,current_setting('pbtest.two')::uuid,auth.uid(),auth.uid(),'todo','accepted');
 exception when others then if position('gerenciados pelo sistema' in sqlerrm)>0 then denied:=true; else raise; end if; end;
 if not denied then raise exception 'Remetente forjado foi permitido'; end if;
end $$;
select set_config('pbtest.first',public.handoff_task(current_setting('pbtest.task')::uuid,current_setting('pbtest.one')::uuid,'execution',null,0,'Primeiro repasse')::text,true);
reset role;
select set_config('request.jwt.claims',jsonb_build_object('sub',current_setting('pbtest.one'),'role','authenticated')::text,true);
set local role authenticated;
select set_config('pbtest.second',public.handoff_task(current_setting('pbtest.task')::uuid,current_setting('pbtest.two')::uuid,'execution',null,0,'Segundo repasse')::text,true);
reset role;
select set_config('request.jwt.claims',jsonb_build_object('sub',current_setting('pbtest.two'),'role','authenticated')::text,true);
set local role authenticated;
do $$ declare a public.task_assignments; t public.tasks; p public.task_assignments; denied boolean:=false; begin
 select * into a from public.task_assignments where id=current_setting('pbtest.second')::uuid;
 select * into t from public.tasks where id=a.task_id;
 select * into p from public.task_assignments where id=a.return_to_assignment_id;
 begin perform public.apply_task_completion_plan(a.id,'return',t.row_version+1,a.from_user_id,p.id,p.from_user_id,p.return_to_assignment_id,null); exception when others then if position('alterada' in sqlerrm)>0 then denied:=true; else raise; end if;end;
 if not denied then raise exception 'Plano desatualizado foi aceito';end if;
 perform public.apply_task_completion_plan(a.id,'return',t.row_version,a.from_user_id,p.id,p.from_user_id,p.return_to_assignment_id,null);
end $$;
reset role;
do $$ begin if not exists(select 1 from public.tasks where id=current_setting('pbtest.task')::uuid and assigned_to=current_setting('pbtest.one')::uuid and status='execution' and workflow_state='in_progress') then raise exception 'Atividade não voltou aberta ao primeiro executor';end if;end $$;
select set_config('pbtest.resume',(select id::text from public.task_assignments where task_id=current_setting('pbtest.task')::uuid and to_user_id=current_setting('pbtest.one')::uuid and status='accepted'),true);
select set_config('request.jwt.claims',jsonb_build_object('sub',current_setting('pbtest.one'),'role','authenticated')::text,true);
set local role authenticated;
select public.apply_task_completion_plan(a.id,'return',t.row_version,a.from_user_id,p.id,p.from_user_id,p.return_to_assignment_id,null) from public.task_assignments a join public.tasks t on t.id=a.task_id join public.task_assignments p on p.id=a.return_to_assignment_id where a.id=current_setting('pbtest.resume')::uuid;
reset role;
do $$ begin if not exists(select 1 from public.tasks where id=current_setting('pbtest.task')::uuid and assigned_to=current_setting('pbtest.owner')::uuid and status='execution' and workflow_state='in_progress') then raise exception 'Atividade não voltou aberta ao responsável original';end if;end $$;
select set_config('pbtest.resume',(select id::text from public.task_assignments where task_id=current_setting('pbtest.task')::uuid and to_user_id=current_setting('pbtest.owner')::uuid and status='accepted'),true);
select set_config('request.jwt.claims',jsonb_build_object('sub',current_setting('pbtest.owner'),'role','authenticated')::text,true);
set local role authenticated;
select public.apply_task_completion_plan(a.id,'finish',t.row_version,null,null,null,null,null) from public.task_assignments a join public.tasks t on t.id=a.task_id where a.id=current_setting('pbtest.resume')::uuid;
reset role;
do $$ begin if not exists(select 1 from public.tasks where id=current_setting('pbtest.task')::uuid and status='done') then raise exception 'Responsável original não concluiu atividade';end if;end $$;
select 'PASS plano C#, proteção de concorrência, retornos encadeados e conclusão' as resultado;
rollback;
