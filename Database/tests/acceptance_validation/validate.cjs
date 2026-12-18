const { PGlite } = require(require('path').join(require('os').tmpdir(), 'pulseboard-isolated-validation', 'node_modules', '@electric-sql', 'pglite'));
const fs = require('fs'); const path = require('path');
(async()=>{
const db = new PGlite(); const f = JSON.parse(fs.readFileSync(path.join(__dirname,'functions.json'),'utf8')); const run=async(q)=>db.exec(q); const get=async(q)=>(await db.query(q)).rows;
await run(`create role anon; create role authenticated; create role service_role; create schema private; create schema auth;
create function auth.uid() returns uuid language sql stable as $$ select nullif(current_setting('request.jwt.claim.sub',true),'')::uuid $$;
create table public.profiles(id uuid primary key, is_active boolean default true, role text default 'user', team_id uuid);
create table public.boards(id uuid primary key, owner_id uuid, settings jsonb default '[]');
create table public.task_collaborators(task_id uuid,user_id uuid);
create table public.task_checklists(task_id uuid,is_completed boolean default false);
create table public.tasks(row_version bigint default 1,start_date timestamptz,total_minutes_spent int default 0,sla_minutes int,parent_task_id uuid,position_index int, id uuid primary key default gen_random_uuid(), board_id uuid not null, title text default 'task', assigned_to uuid, created_by uuid, accountable_owner_id uuid, status text default 'todo', workflow_state text default 'inbox', acceptance_by uuid, accepted_at timestamptz, completed_at timestamptz, archived_at timestamptz, custom_fields jsonb not null default '{}', due_date timestamptz, estimated_minutes integer default 0, updated_at timestamptz default now());
create table public.task_assignments(id uuid primary key default gen_random_uuid(),task_id uuid not null, from_user_id uuid,to_user_id uuid not null,assigned_by uuid not null,stage text,status text default 'pending',notes text,acceptance_criteria text,due_date timestamptz,estimated_minutes integer default 0,requires_acceptance boolean default false,acceptance_by uuid,accepted_at timestamptz,response_note text,completed_at timestamptz,created_at timestamptz default now(),updated_at timestamptz default now());
create table public.task_followers(task_id uuid,user_id uuid,reason text,unique(task_id,user_id));
create table public.task_dependencies(task_id uuid,depends_on_task_id uuid);
create table public.task_comments(task_id uuid,user_id uuid,content text,message_type text,created_at timestamptz);
create table public.activity_log(task_id uuid,board_id uuid,user_id uuid,action text,details jsonb);
create table public.task_approval_steps(id uuid default gen_random_uuid(),task_id uuid,status text);
create table public.notifications(user_id uuid,recipient_id uuid,actor_id uuid,task_id uuid,board_id uuid,type text,title text,message text,action_url text,priority text,deduplication_key text unique);
create function private.can_edit_task(uuid) returns boolean language sql as $$select true$$;
create function public.can_manage_user(uuid) returns boolean language sql as $$select false$$;
create function private.emit_assignment_response(uuid,text) returns void language plpgsql as $$begin return; end$$;
create function public.add_task_approval_step(uuid,integer,uuid) returns uuid language sql as $$select null::uuid$$;
create function public.delete_task_approval_step(uuid) returns void language sql as $$select$$;
create function public.decide_task_approval(uuid,text,text) returns void language sql as $$select$$;
create function public.activate_task_approval_if_required(uuid) returns void language sql as $$select$$;
create function public.review_task(uuid,text,text) returns void language sql as $$select$$;
create function private.add_task_approval_step_impl(uuid,integer,uuid) returns uuid language sql as $$select null::uuid$$;
create function private.delete_task_approval_step_impl(uuid) returns void language sql as $$select$$;
create function private.decide_task_approval_impl(uuid,text,text) returns void language sql as $$select$$;`);
for(const x of f) await run(x.def);
const extra=JSON.parse(fs.readFileSync(path.join(__dirname,'extra.json'),'utf8'));for(const x of extra) await run(x.def);
await run(`create trigger prepare_task_assignment_change before update of assigned_to on public.tasks for each row execute function private.prepare_task_assignment_change();
create trigger guard_task_test before insert or update on public.tasks for each row execute function private.guard_task_test();
create trigger guard_test_assignment before update or delete on public.task_assignments for each row execute function private.guard_test_assignment();
create trigger protect_assignment_identity before update on public.task_assignments for each row execute function private.protect_assignment_identity();
create trigger validate_task_integrity before insert or update on public.tasks for each row execute function private.validate_task_integrity();
create trigger start_required_approval after update of status on public.tasks for each row execute function private.start_required_approval();
create trigger task_assignment_notification after insert or update of assigned_to on public.tasks for each row execute function public.notify_task_assignment_change();`);
const A='00000000-0000-0000-0000-000000000001', B='00000000-0000-0000-0000-000000000002', C='00000000-0000-0000-0000-000000000003', P='10000000-0000-0000-0000-000000000001';
await run(`insert into public.profiles(id) values ('${A}'),('${B}'),('${C}');insert into public.boards(id,owner_id,settings) values ('${P}','${A}','[{"id":"todo"},{"id":"review"},{"id":"testing"},{"id":"done"}]'); select set_config('request.jwt.claim.sub','${A}',false);
insert into public.tasks(id,board_id,assigned_to,created_by,status) values ('20000000-0000-0000-0000-000000000001','${P}','${B}','${A}','todo');
insert into public.tasks(id,board_id,assigned_to,created_by,status,workflow_state,acceptance_by) values ('20000000-0000-0000-0000-000000000002','${P}','${A}','${A}','review','waiting_review','${A}');
insert into public.task_assignments(task_id,to_user_id,assigned_by,stage,status,completed_at) values ('20000000-0000-0000-0000-000000000002','${B}','${A}','review','completed',now());
insert into public.task_approval_steps(task_id,status) values ('20000000-0000-0000-0000-000000000002','pending');`);
await run(`insert into public.tasks(id,board_id,assigned_to,created_by,status) values ('20000000-0000-0000-0000-000000000003','${P}','${B}','${A}','todo'); select set_config('request.jwt.claim.sub','${B}',false); select public.start_task_test('20000000-0000-0000-0000-000000000003','${C}','testing','rodada antiga');`);
await run(`select set_config('request.jwt.claim.sub','${A}',false); insert into public.tasks(id,board_id,assigned_to,created_by,status,acceptance_by) values ('20000000-0000-0000-0000-000000000004','${P}','${B}','${A}','todo','${A}');update public.task_assignments set requires_acceptance=true,acceptance_by='${A}' where task_id='20000000-0000-0000-0000-000000000004';`);
const migration=fs.readFileSync(path.resolve(__dirname, '../../../supabase/migrations/20261211163505_remove_task_acceptance_and_approvals.sql'),'utf8'); await run(migration);
const handoffMigration=fs.readFileSync(path.resolve(__dirname,'../../../supabase/migrations/20261211172239_return_completed_handoff.sql'),'utf8');await run(handoffMigration);
const hardening=fs.readFileSync(path.resolve(__dirname,'../../../supabase/migrations/20261211172717_harden_handoff_return_origin.sql'),'utf8');await run(hardening);
const planned=fs.readFileSync(path.resolve(__dirname,'../../../supabase/migrations/20261211181340_apply_task_completion_plan.sql'),'utf8');await run(planned);
const testReturn=fs.readFileSync(path.resolve(__dirname,'../../../supabase/migrations/20261211184231_return_test_result_to_sender.sql'),'utf8');await run(testReturn);
function check(x,m){if(!x)throw Error(m);console.log('PASS '+m)}
await run(`select set_config('request.jwt.claim.sub','${B}',false); select public.respond_task_assignment((select id from public.task_assignments where task_id='20000000-0000-0000-0000-000000000004'),'complete',null);`);
check((await get(`select status from public.tasks where id='20000000-0000-0000-0000-000000000004'`))[0].status==='done','tarefa com aprovação legada conclui sem aceite');
let current=(await get(`select a.status,t.status stage,t.custom_fields->'testing'->>'assignment' round from public.tasks t join public.task_assignments a on a.id=(t.custom_fields->'testing'->>'assignment')::uuid where t.id='20000000-0000-0000-0000-000000000003'`))[0];check(current.status==='accepted'&&current.stage==='testing','rodada em andamento migra sem ser concluída');
await run(`select set_config('request.jwt.claim.sub','${C}',false);select public.finish_task_test('20000000-0000-0000-0000-000000000003','${current.round}','return','ajuste');`);
current=(await get(`select assigned_to,status from public.tasks where id='20000000-0000-0000-0000-000000000003'`))[0];check(current.assigned_to===B&&current.status==='todo','rodada anterior devolve após migração');
let row=(await get(`select t.status,t.workflow_state,a.status as assignment from public.tasks t join public.task_assignments a on a.task_id=t.id where t.id='20000000-0000-0000-0000-000000000001'`))[0];check(row.status==='todo'&&row.workflow_state==='in_progress'&&row.assignment==='accepted','atribuição pendente permanece aberta e disponível');
row=(await get(`select assigned_to,status,workflow_state from public.tasks where id='20000000-0000-0000-0000-000000000002'`))[0];check(row.assigned_to===B&&row.status==='review'&&row.workflow_state==='in_progress','revisão pendente retorna ao executor sem concluir');
row=(await get(`select status from public.task_approval_steps`))[0];check(row.status==='cancelled','aprovação pendente cancelada com histórico preservado');
await run(`select set_config('request.jwt.claim.sub','${B}',false); select public.start_task_test('20000000-0000-0000-0000-000000000001','${C}','testing','verificar');`);
row=(await get(`select t.assigned_to,t.status,a.status as assignment,t.custom_fields->'testing'->>'assignment' round from public.tasks t join public.task_assignments a on a.id=(t.custom_fields->'testing'->>'assignment')::uuid where t.id='20000000-0000-0000-0000-000000000001'`))[0];check(row.assigned_to===C&&row.status==='testing'&&row.assignment==='accepted','rodada atribuída diretamente ao testador');let round=row.round;
let blocked=false;try{await run(`update public.tasks set status='done' where id='20000000-0000-0000-0000-000000000001'`)}catch(e){blocked=true}check(blocked,'atividade em teste não pode avançar por atualização direta');
let denied=false;try{await run(`select public.finish_task_test('20000000-0000-0000-0000-000000000001','${round}','approve',null)`)}catch(e){denied=true}check(denied,'outra pessoa não pode encerrar o teste');
await run(`select set_config('request.jwt.claim.sub','${C}',false);`);
let emptyNote=false;try{await run(`select public.finish_task_test('20000000-0000-0000-0000-000000000001','${round}','return',' ')`)}catch(e){emptyNote=true}check(emptyNote,'devolução exige descrição de correções');
await run(`select public.finish_task_test('20000000-0000-0000-0000-000000000001','${round}','return','Corrigir falha');`);
row=(await get(`select assigned_to,status,workflow_state,custom_fields from public.tasks where id='20000000-0000-0000-0000-000000000001'`))[0];check(row.assigned_to===B&&row.status==='todo'&&row.workflow_state==='changes_requested'&&!row.custom_fields.testing,'devolução retorna ao executor e etapa anterior');
await run(`select set_config('request.jwt.claim.sub','${B}',false); select public.start_task_test('20000000-0000-0000-0000-000000000001','${C}','testing','reteste');`);
round=(await get(`select custom_fields->'testing'->>'assignment' round from public.tasks where id='20000000-0000-0000-0000-000000000001'`))[0].round;
await run(`select set_config('request.jwt.claim.sub','${C}',false); select public.finish_task_test('20000000-0000-0000-0000-000000000001','${round}','approve',null);`);
row=(await get(`select status,workflow_state,custom_fields,assigned_to from public.tasks where id='20000000-0000-0000-0000-000000000001'`))[0];check(row.status==='todo'&&row.workflow_state==='in_progress'&&row.assigned_to===B&&!row.custom_fields.testing,'teste OK devolve atividade aberta ao executor');
check((await get(`select content from public.task_comments where task_id='20000000-0000-0000-0000-000000000001' and content like 'Teste aprovado.%'`)).length===1,'resultado positivo fica registrado na conversa');
denied=false;try{await run(`select public.finish_task_test('20000000-0000-0000-0000-000000000001','${round}','approve',null)`)}catch(e){denied=true}check(denied,'rodada encerrada não pode ser aprovada novamente');
await run(`grant usage on schema public,private,auth to authenticated; grant select,update on public.task_assignments,public.tasks to authenticated;
create function private.is_task_approval_participant(uuid) returns boolean language sql as 'select false';
alter table public.tasks enable row level security;alter table public.task_assignments enable row level security;
create policy tasks_read on public.tasks for select to authenticated using ((select private.can_read_task(id)) or (select private.is_task_approval_participant(id)));
create policy tasks_update on public.tasks for update to authenticated using ((select private.can_edit_task(id))) with check ((select private.can_edit_task(id)));
create policy assignments_read on public.task_assignments for select to authenticated using (to_user_id=(select auth.uid()) or from_user_id=(select auth.uid()) or assigned_by=(select auth.uid()) or (select private.can_read_task(task_id)));
create policy assignments_update on public.task_assignments for update to authenticated using (to_user_id=(select auth.uid()) or (select private.can_edit_task(task_id))) with check (to_user_id=(select auth.uid()) or (select private.can_edit_task(task_id)));`);
await run(`set role authenticated;`);
await run(`select set_config('request.jwt.claim.sub','${C}',false)`);let visible=await get(`select id from public.tasks where id='20000000-0000-0000-0000-000000000002'`);check(visible.length===0,'RLS impede leitura de tarefa fora do escopo');
let changed=await get(`update public.tasks set title='invasao' where id='20000000-0000-0000-0000-000000000002' returning id`);check(changed.length===0,'RLS impede alteração de tarefa fora do escopo');
await run(`select set_config('request.jwt.claim.sub','${B}',false)`);visible=await get(`select id from public.tasks where id='20000000-0000-0000-0000-000000000002'`);check(visible.length===1,'RLS permite ao executor acessar sua tarefa');
let canReject=false;try{await run(`select public.respond_task_assignment('00000000-0000-0000-0000-000000000000','reject','não');`);canReject=true}catch(e){}check(!canReject,'RPC pública recusa ação antiga de rejeição');
let oldApproval=true;try{await run(`select public.add_task_approval_step('00000000-0000-0000-0000-000000000000',1,'00000000-0000-0000-0000-000000000000');`)}catch(e){oldApproval=false}check(!oldApproval,'usuário autenticado não acessa aprovação antiga');
await run(`reset role;`);
await run(`select set_config('request.jwt.claim.sub','${A}',false);insert into public.tasks(id,board_id,assigned_to,created_by,status) values ('20000000-0000-0000-0000-000000000005','${P}','${B}','${A}','todo');insert into public.task_checklists(task_id,is_completed) values ('20000000-0000-0000-0000-000000000005',false);select set_config('request.jwt.claim.sub','${B}',false);select public.start_task_test('20000000-0000-0000-0000-000000000005','${C}','testing','teste');select set_config('request.jwt.claim.sub','${C}',false);`);
let blockedRound=(await get(`select custom_fields->'testing'->>'assignment' round from public.tasks where id='20000000-0000-0000-0000-000000000005'`))[0].round;await run(`select public.finish_task_test('20000000-0000-0000-0000-000000000005','${blockedRound}','approve','OK')`);
let still=(await get(`select status,custom_fields from public.tasks where id='20000000-0000-0000-0000-000000000005'`))[0];check(still.status==='todo'&&!still.custom_fields.testing,'teste OK retorna aberto mesmo com checklist pendente');
await run(`select set_config('request.jwt.claim.sub','${A}',false);insert into public.tasks(id,board_id,assigned_to,created_by,status) values ('20000000-0000-0000-0000-000000000006','${P}','${A}','${A}','todo');`);
let h1=(await get(`select public.handoff_task('20000000-0000-0000-0000-000000000006','${B}','testing',null,0,'primeiro') id`))[0].id;
await run(`select set_config('request.jwt.claim.sub','${B}',false)`);let h2=(await get(`select public.handoff_task('20000000-0000-0000-0000-000000000006','${C}','testing',null,0,'segundo') id`))[0].id;
await run(`select set_config('request.jwt.claim.sub','${C}',false);select public.respond_task_assignment('${h2}','complete',null)`);
let chain=(await get(`select assigned_to,status,workflow_state from public.tasks where id='20000000-0000-0000-0000-000000000006'`))[0];check(chain.assigned_to===B&&chain.status==='testing'&&chain.workflow_state==='in_progress','conclusão retorna ao responsável anterior com atividade aberta');
let next=(await get(`select id from public.task_assignments where task_id='20000000-0000-0000-0000-000000000006' and to_user_id='${B}' and status='accepted'`))[0].id;
let retry=false;try{await run(`select public.respond_task_assignment('${h2}','complete',null)`)}catch(e){retry=true}check(retry,'etapa de repasse não pode ser concluída duas vezes');
await run(`select set_config('request.jwt.claim.sub','${B}',false);select public.respond_task_assignment('${next}','complete',null)`);
chain=(await get(`select assigned_to,status from public.tasks where id='20000000-0000-0000-0000-000000000006'`))[0];check(chain.assigned_to===A&&chain.status==='testing','repasses encadeados voltam para a pessoa anterior');
next=(await get(`select id from public.task_assignments where task_id='20000000-0000-0000-0000-000000000006' and to_user_id='${A}' and status='accepted'`))[0].id;
await run(`select set_config('request.jwt.claim.sub','${A}',false);select public.respond_task_assignment('${next}','complete',null)`);
chain=(await get(`select status from public.tasks where id='20000000-0000-0000-0000-000000000006'`))[0];check(chain.status==='done','responsável original pode concluir a atividade');
await run(`select set_config('request.jwt.claim.sub','${A}',false);insert into public.tasks(id,board_id,assigned_to,created_by,status) values ('20000000-0000-0000-0000-000000000007','${P}','${A}','${A}','todo');`);
let plannedId=(await get(`select public.handoff_task('20000000-0000-0000-0000-000000000007','${B}','testing',null,0,'plano') id`))[0].id;
let details=(await get(`select a.return_to_assignment_id parent,t.row_version from public.task_assignments a join public.tasks t on t.id=a.task_id where a.id='${plannedId}'`))[0];
await run(`select set_config('request.jwt.claim.sub','${B}',false)`);let stale=false;try{await run(`select public.apply_task_completion_plan('${plannedId}','return',${details.row_version+1},'${A}','${details.parent}',null,null,null)`)}catch(e){stale=e.message.includes('alterada')}check(stale,'plano com versão antiga é rejeitado');
let forged=false;try{await run(`select public.apply_task_completion_plan('${plannedId}','return',${details.row_version},'${C}','${details.parent}',null,null,null)`)}catch(e){forged=true}check(forged,'plano com destinatário indevido é rejeitado');
await run(`select public.apply_task_completion_plan('${plannedId}','return',${details.row_version},'${A}','${details.parent}',null,null,null)`);let plannedTask=(await get(`select assigned_to,status from public.tasks where id='20000000-0000-0000-0000-000000000007'`))[0];check(plannedTask.assigned_to===A&&plannedTask.status==='testing','plano de retorno é aplicado atomicamente');

const testingMigration = path.join(__dirname, '../../../supabase/migrations/20261215143000_task_test_result_plan.sql');
await run(fs.readFileSync(testingMigration, 'utf8'));
const versionMigration = fs.readFileSync(path.join(__dirname, '../../boards_reliability_upgrade.sql'), 'utf8');
await run(versionMigration.match(/create or replace function private\.increment_task_version\(\)[\s\S]*?execute function private\.increment_task_version\(\);/)[0]);
const planTaskId = '20000000-0000-0000-0000-000000000008';
const planInput = (sql, params) => db.query(sql, params);
const setActor = id => planInput("select set_config('request.jwt.claim.sub',$1,false)", [id]);
const readPlanTask = async () => (await planInput(
    "select row_version,status,assigned_to,workflow_state,custom_fields from public.tasks where id=$1", [planTaskId])).rows[0];
await setActor(A);
await planInput("insert into public.tasks(id,board_id,assigned_to,created_by,status) values ($1,$2,$3,$3,'todo')", [planTaskId,P,A]);
await run("set role authenticated");
const handoffSql = "select public.apply_task_handoff_plan($1,$2,$3,$4,null,0,null,null)";
const testStartSql = "select public.apply_task_test_start_plan($1,$2,$3,$4,null)";
const testResultSql = "select public.apply_task_test_result_plan($1,$2,$3,$4,$5,$6,$7,$8,$9)";
let planTask = await readPlanTask();
await planInput(handoffSql, [planTaskId,planTask.row_version,B,'review']);
await setActor(B);
planTask = await readPlanTask();
let invalidVersion = false;
try { await planInput(testStartSql, [planTaskId,planTask.row_version-1,C,'testing']); }
catch (error) { invalidVersion = error.message.includes('alterada'); }
check(invalidVersion,'início de teste por plano rejeita uma revisão antiga');
await planInput(testStartSql, [planTaskId,planTask.row_version,C,'testing']);
await setActor(C);
planTask = await readPlanTask();
const roundPlan = [planTaskId,planTask.custom_fields.testing.assignment,planTask.row_version];
let invalidOutcome = false;
try { await planInput(testResultSql, [...roundPlan,'approve',null,'Teste aprovado.','completed','question','in_progress']); }
catch (error) { invalidOutcome = error.message.includes('incompatível'); }
check(invalidOutcome,'plano de teste rejeita um resultado inconsistente');
await planInput(testResultSql, [...roundPlan,'approve',null,'Teste aprovado.','completed','comment','in_progress']);
await setActor(B);
planTask = await readPlanTask();
check(planTask.assigned_to===B && planTask.status==='review' && planTask.workflow_state==='in_progress'
    && !planTask.custom_fields.testing,'plano de repasse, início e término preserva a etapa e o executor anterior');
await run("reset role");


await run(`create table public.automations(id uuid primary key, board_id uuid, title text,
  is_active boolean,trigger_type text,trigger_value text,action_type text,action_payload text);
alter table public.tasks add column if not exists priority text default 'medium';
create unique index if not exists acceptance_notifications_dedup_uq on public.notifications(deduplication_key);`);
const automationMigration = path.join(__dirname, '../../../supabase/migrations/20261216102000_task_automation_plans.sql');
await run(fs.readFileSync(automationMigration, 'utf8'));
await run(fs.readFileSync(path.join(__dirname,
    '../../../supabase/migrations/20261217214243_persist_task_handoff_and_test_plans.sql'), 'utf8'));
const permissions = (await planInput(`select
  has_function_privilege('anon','public.persist_task_handoff_plan(uuid,bigint,text,uuid,text,timestamptz,integer,text,text,uuid,text)','execute') as anon_handoff,
  has_function_privilege('anon','public.persist_task_test_return_plan(uuid,uuid,bigint,text,text,text,text,text,text,uuid,text,uuid)','execute') as anon_return`)).rows[0];
check(!permissions.anon_handoff && !permissions.anon_return,'planos de repasse e teste recusam chamadas anônimas');
await run(`create trigger execute_task_automations before update of status,priority,assigned_to on public.tasks
  for each row execute function public.execute_task_automations();`);
await planInput(`insert into public.automations values
  (gen_random_uuid(),$1,'Aviso de repasse',true,'assignment_change','any','notify_manager',null),
  (gen_random_uuid(),$1,'Prioridade de teste',true,'status_change','testing','set_priority','high')`, [P]);

async function evalAutomation(actor, name, query, args) {
    const prepare = async (plan, probe) => (await db.query(
        "select public.stage_task_automation($1,$2,$3,$4) as token",
        [actor,name,plan && JSON.stringify(plan),probe])).rows[0].token;
    const invoke = token => db.transaction(async tx => {
        await tx.exec("set local role authenticated");
        await tx.query(`select set_config('request.jwt.claim.sub',$1,true),
          set_config('request.path',$2,true),set_config('request.headers',$3,true)`,
          [actor,'/rpc/'+name,JSON.stringify({ 'x-pulseboard-automation-token': token })]);
        await tx.query(query,args);
    });
    const probe = await prepare(null,null);
    let snapshots = null;
    try { await invoke(probe); }
    catch (error) {
        if (error.code !== 'PBA01') throw error;
        snapshots = JSON.parse(error.detail);
    }
    check(snapshots?.length > 0, name + ' observa a automação antes de gravar');
    const decisions = Object.fromEntries(snapshots.map(snapshot => [
        snapshot.taskId + ':' + snapshot.version,
        { snapshot,decision:{
            firedRules:snapshot.rules.map(rule => rule.id),
            notifications:snapshot.rules.filter(rule => rule.action==='notify_manager').map(rule => rule.id),
            priority:snapshot.rules.find(rule => rule.action==='set_priority')?.value
        }}
    ]));
    await invoke(await prepare(decisions,probe));
}

const automationTask = '20000000-0000-0000-0000-000000000009';
await setActor(A);
await planInput("insert into public.tasks(id,board_id,assigned_to,created_by,status) values ($1,$2,$3,$3,'todo')",
    [automationTask,P,A]);
const autoState = async () => (await planInput(
    "select row_version,status,priority,assigned_to,custom_fields from public.tasks where id=$1",[automationTask])).rows[0];
const openAssignment = async (task, recipient) => (await planInput(
    `select id,return_to_assignment_id from public.task_assignments where task_id=$1
      and to_user_id=$2 and status in ('pending','accepted') order by created_at desc,id desc limit 1`,
    [task,recipient])).rows[0];
const persistHandoff = 'select public.persist_task_handoff_plan($1,$2,$3,$4,$5,null,$6,$7,null,$8,$9)';
const persistTestReturn = 'select public.persist_task_test_return_plan($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12)';
async function rejectsWorkflow(actor, sql, args, message) {
    let error;
    try {
        await db.transaction(async tx => {
            await tx.exec('set local role authenticated');
            await tx.query("select set_config('request.jwt.claim.sub',$1,true)", [actor]);
            await tx.query(sql,args);
        });
    } catch (caught) {
        error = caught;
    }
    const messages = Array.isArray(message) ? message : [message];
    check(messages.some(expected => error?.message.includes(expected)),
        'persistência recusa plano inválido: ' + (error?.message ?? 'nenhum erro'));
}
const activeA = await openAssignment(automationTask,A);
let beforeAuto = await autoState();
await rejectsWorkflow(A,persistHandoff,[automationTask,beforeAuto.row_version,'handoff',B,'review',
    0,null,null,null],'etapa anterior mudou');
await evalAutomation(A,'persist_task_handoff_plan',persistHandoff,[automationTask,beforeAuto.row_version,
    'handoff',B,'review',0,'Revisar',activeA.id,null]);
beforeAuto = await autoState();
const activeB = await openAssignment(automationTask,B);
await rejectsWorkflow(B,persistHandoff,[automationTask,beforeAuto.row_version-1,'test',C,'testing',
    0,'Testar',activeB.id,'review'],'Atividade alterada');
await evalAutomation(B,'persist_task_handoff_plan',persistHandoff,[automationTask,beforeAuto.row_version,
    'test',C,'testing',0,'Testar',activeB.id,'review']);
beforeAuto = await autoState();
check(beforeAuto.priority==='high' && beforeAuto.assigned_to===C,'automação e início de teste gravam juntos');
const testReturnPlan = [
    automationTask,beforeAuto.custom_fields.testing.assignment,beforeAuto.row_version,
    'return','ajustar','Teste com correções necessárias.\najustar','rejected','question','changes_requested',
    B,'review',activeB.id
];
await rejectsWorkflow(B,persistTestReturn,testReturnPlan,'encerrar');
await rejectsWorkflow(C,persistTestReturn,[...testReturnPlan.slice(0,11),activeA.id],'etapa anterior mudou');
await evalAutomation(C,'persist_task_test_return_plan',persistTestReturn,testReturnPlan);
const afterAuto = await autoState();
check(afterAuto.status==='review' && afterAuto.assigned_to===B && !afterAuto.custom_fields.testing,
    'automação e devolução de teste preservam a etapa e o responsável');
check((await planInput("select count(*)::int n from public.notifications where task_id=$1 and type='automation'",[automationTask]))
    .rows[0].n===1,'repasses e testes deduplicam avisos da mesma automação');
await rejectsWorkflow(C,persistTestReturn,testReturnPlan,['Atividade alterada','Sem permissão para encerrar']);


const completionSql = "select public.apply_task_completion_plan($1,$2,$3,$4,$5,$6,$7,$8)";
const completion = (await planInput(`select a.id,p.id as parent,p.from_user_id as previous_sender,
    p.return_to_assignment_id as previous_assignment
  from public.task_assignments a join public.task_assignments p on p.id=a.return_to_assignment_id
  where a.task_id=$1 and a.to_user_id=$2 and a.status='accepted'`, [automationTask,B])).rows[0];
await evalAutomation(B,'apply_task_completion_plan',completionSql,[
    completion.id,'return',afterAuto.row_version,A,completion.parent,completion.previous_sender,completion.previous_assignment,null
]);
check((await autoState()).assigned_to===A,'conclusão encadeada aplica a automação e retorna à pessoa anterior');

const conversationMigration = fs.readFileSync(path.join(__dirname, '../../install_task_chat.sql'), 'utf8');
await run(conversationMigration.match(/create or replace function public\.return_task_with_question\([\s\S]*?end \$\$;/)[0]);
await run(`alter table public.task_comments add column if not exists id uuid default gen_random_uuid();
create or replace function public.is_manager() returns boolean language sql stable as
  $$select false$$;
alter table public.task_comments enable row level security;
create policy automation_fixture_comment_insert on public.task_comments for insert to authenticated
  with check (user_id=auth.uid() and task_id is not null);
create policy automation_fixture_comment_select on public.task_comments for select to authenticated
  using (user_id=auth.uid());
grant select,insert on public.task_comments to authenticated;`);
const questionTask = await autoState();
const currentA = await openAssignment(automationTask,A);
await evalAutomation(A,'persist_task_handoff_plan',persistHandoff,
    [automationTask,questionTask.row_version,'question',B,questionTask.status,0,'Pode conferir este ponto?',currentA.id,null]);
check((await autoState()).assigned_to===B && (await planInput(
    "select count(*)::int n from public.task_comments where task_id=$1 and content=$2",
    [automationTask,'Pode conferir este ponto?'])).rows[0].n===1,
    'devolução com dúvida grava conversa, repasse e automação uma única vez');

const approvalTask = '20000000-0000-0000-0000-000000000010';
await setActor(A);
await planInput("insert into public.tasks(id,board_id,assigned_to,created_by,status) values ($1,$2,$3,$3,'todo')",
    [approvalTask,P,A]);
const approvalParent = await openAssignment(approvalTask,A);
const approvalVersion = (await planInput('select row_version from public.tasks where id=$1',[approvalTask])).rows[0].row_version;
await planInput(persistHandoff,[approvalTask,approvalVersion,'test',C,'testing',0,'Confirme',approvalParent.id,'todo']);
const approvalRound = (await planInput(
    "select row_version,custom_fields->'testing'->>'assignment' as id from public.tasks where id=$1",[approvalTask])).rows[0];
await setActor(C);
await planInput(persistTestReturn,[approvalTask,approvalRound.id,approvalRound.row_version,'approve',null,
    'Teste aprovado.','completed','comment','in_progress',A,'todo',approvalParent.id]);
const approvalState = (await planInput(
    'select assigned_to,status,workflow_state,custom_fields from public.tasks where id=$1',[approvalTask])).rows[0];
check(approvalState.assigned_to===A && approvalState.status==='todo' && approvalState.workflow_state==='in_progress'
    && !approvalState.custom_fields.testing && (await planInput(
        "select count(*)::int n from public.task_comments where task_id=$1 and content='Teste aprovado.'",
        [approvalTask])).rows[0].n===1,
    'aprovação de teste retorna a atividade aberta e registra a conversa no novo contrato');

await db.close();
})().catch(e=>{console.error(e.message,e.cause||'');process.exitCode=1});
