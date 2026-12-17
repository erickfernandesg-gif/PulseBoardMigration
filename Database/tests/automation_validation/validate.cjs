const assert = require('node:assert/strict');
const { join } = require('node:path');
const { readFileSync } = require('node:fs');
const { randomUUID } = require('node:crypto');
const { PGlite } = require(join(require('node:os').tmpdir(),
    'pulseboard-isolated-validation/node_modules/@electric-sql/pglite'));

const root = join(__dirname, '../../..');
const triggerMigration = join(root, 'supabase/migrations/20261216102000_task_automation_plans.sql');
const [owner, outsider, assignee, board, otherBoard, first, second, mirrored] = Array.from({ length: 8 }, randomUUID);

async function createFixture() {
    const db = new PGlite();
    await db.exec(`
        create role anon;
        create role authenticated;
        create role service_role;
        create schema private;
        create schema auth;
        create function auth.uid() returns uuid language sql stable as
          $$select nullif(current_setting('request.jwt.claim.sub',true),'')::uuid$$;
        create table public.tasks(
          id uuid primary key, board_id uuid, title text, status text, priority text, assigned_to uuid,
          due_date timestamptz, row_version bigint not null default 1, workflow_state text, position_index integer default 0,
          status_updated_at timestamptz default now(), updated_at timestamptz default now(), archived_at timestamptz, client_id uuid, start_date timestamptz,
          custom_fields jsonb not null default '{}',description text,target_month text,estimated_minutes integer default 0,
          sla_minutes integer,planned_value numeric,is_blocked boolean default false,blocker_reason text);
        create table public.task_collaborators(task_id uuid,user_id uuid,role text,created_at timestamptz,unique(task_id,user_id));
        create table public.boards(id uuid primary key, owner_id uuid, name text, status text, settings jsonb);
        create table public.profiles(id uuid primary key, is_active boolean, role text, full_name text, email text);
        create table public.automations(id uuid primary key, board_id uuid, title text, is_active boolean,
          trigger_type text, trigger_value text, action_type text, action_payload text);
        create table public.notifications(recipient_id uuid, user_id uuid, actor_id uuid, task_id uuid, board_id uuid,
          type text, title text, message text, action_url text, priority text, deduplication_key text unique);
        create table public.activity_log(task_id uuid, board_id uuid, user_id uuid, action text, details jsonb);
        create table public.task_field_mirrors(source_task_id uuid, target_task_id uuid, field_name text, is_active boolean default true);
        create table public.teams(id uuid);
        create function private.can_edit_board(p_id uuid) returns boolean language sql stable security definer set search_path='' as
          $$select exists(select from public.boards where id=p_id and owner_id=auth.uid())$$;
        create function private.can_edit_task(p_id uuid) returns boolean language sql stable security definer set search_path='' as
          $$select coalesce((select private.can_edit_board(board_id) from public.tasks where id=p_id),false)$$;
        alter table public.tasks enable row level security;
        create policy authorized_tasks on public.tasks to authenticated using (private.can_edit_board(board_id))
          with check (private.can_edit_board(board_id));
        grant usage on schema private,auth to authenticated;
        grant select,update on public.tasks to authenticated;
        alter table public.task_collaborators enable row level security;
        create policy task_collaborator_fixture on public.task_collaborators to authenticated
          using (private.can_edit_task(task_id)) with check (private.can_edit_task(task_id));
        grant select,insert,delete on public.task_collaborators to authenticated;
        grant select on public.boards,public.profiles,public.teams to authenticated;
    `);
    const planning = readFileSync(join(root, 'Database/boards_reliability_upgrade.sql'), 'utf8');
    const operations = readFileSync(join(root, 'Database/board_operations_suite.sql'), 'utf8');
    const sections = [
        planning.match(/create or replace function private\.increment_task_version\(\)[\s\S]*?execute function private\.increment_task_version\(\);/)[0],
        planning.match(/create or replace function private\.move_task_atomic\([\s\S]*?create or replace function public\.move_task_atomic\([\s\S]*?\$\$;/)[0],
        operations.match(/create or replace function public\.bulk_manage_tasks\([\s\S]*?end \$\$;/)[0],
        operations.match(/create or replace function private\.mirror_task_fields\(\)[\s\S]*?execute function private\.mirror_task_fields\(\);/)[0]
    ];
    sections.push(planning.match(/create or replace function public\.update_task_atomic\([\s\S]*?end \$\$;/)[0]);
    const sla = readFileSync(join(root,'supabase/migrations/20261215124431_sla_deadline_plan.sql'),'utf8');
    sections.push(sla.match(/create or replace function public\.update_task_with_sla_plan\([\s\S]*?end \$\$;/)[0]);
    for (const sql of sections) await db.exec(sql);
    const validateDateRange = planning.match(/if new\.start_date is not null and new\.due_date is not null and new\.due_date<new\.start_date then[\s\S]*?end if;/)[0];
    await db.exec(`
        create function private.validate_fixture_task_dates() returns trigger language plpgsql as
        $$begin ${validateDateRange} return new; end$$;
        create trigger validate_fixture_task_dates before update of start_date, due_date on public.tasks
          for each row execute function private.validate_fixture_task_dates();
    `);
    await db.exec(readFileSync(triggerMigration, 'utf8'));
    await db.exec(`create trigger execute_task_automations before update of status,priority,assigned_to
        on public.tasks for each row execute function public.execute_task_automations();`);
    await db.exec(readFileSync(join(root, 'supabase/migrations/20261210000200_grid_planned_dates.sql'), 'utf8'));

    const columns = JSON.stringify(['todo','review','testing','done'].map(id => ({ id })));
    await db.query("insert into public.boards values ($1,$3,'Quadro','active',$5),($2,$4,'Espelho','active',$5)",
        [board,otherBoard,owner,outsider,columns]);
    await db.query(`insert into public.profiles values
        ($1,true,'manager','Gestor','gestor@example.invalid'),
        ($2,true,'manager','Outro','outro@example.invalid'),
        ($3,true,'user','Executor','executor@example.invalid')`, [owner,outsider,assignee]);
    await db.query(`insert into public.tasks(id,board_id,title,status,priority)
        values ($1,$4,'Primeira','todo','low'),($2,$4,'Segunda','todo','low'),($3,$5,'Espelho','todo','low')`,
        [first,second,mirrored,board,otherBoard]);
    await db.query("insert into public.task_field_mirrors values($1,$2,'status')", [first,mirrored]);

    const rules = [
        [board, 'Etapa move', 'status_change', 'review', 'move_status', 'testing'],
        [board, 'Etapa prioriza', 'status_change', 'review', 'set_priority', 'high'],
        [board, 'Etapa avisa', 'status_change', 'review', 'notify_manager', null],
        [board, 'Prioridade encaminha', 'priority_change', 'critical', 'assign_user', assignee],
        [board, 'Responsável define prazo', 'assignment_change', 'legacy', 'set_due_days', '2'],
        [otherBoard, 'Destino não encadeia', 'status_change', 'testing', 'set_priority', 'critical']
    ];
    for (const rule of rules)
        await db.query('insert into public.automations values(gen_random_uuid(),$1,$2,true,$3,$4,$5,$6)', rule);
    return db;
}

async function rpc(db, role, actor, name, query, args, token) {
    return db.transaction(async tx => {
        await tx.exec('set local role ' + role);
        await tx.query(`select set_config('request.jwt.claim.sub',$1,true),
          set_config('request.path',$2,true),set_config('request.headers',$3,true)`,
          [actor || '', '/rpc/' + name, JSON.stringify(token ? { 'x-pulseboard-automation-token': token } : {})]);
        return (await tx.query(query, args)).rows;
    });
}

const stageSql = 'select public.stage_task_automation($1,$2,$3,$4) as token';
const move = 'select public.move_task_atomic($1,$2,$3)';
const grid = 'select public.edit_grid_activity($1,$2,$3,$4)';
const batch = 'select public.bulk_manage_tasks($1,$2,$3,$4,$5,$6,$7)';
const stage = async (db, name, plan = null, probe = null) =>
    (await rpc(db, 'service_role', null, 'stage_task_automation', stageSql,
        [owner,name,plan && JSON.stringify(plan),probe]))[0].token;
const state = async (db, id) => (await db.query(
    'select status,priority,assigned_to,due_date,row_version from public.tasks where id=$1', [id])).rows[0];
const count = async (db, table) => (await db.query('select count(*)::int as n from public.' + table)).rows[0].n;

async function observe(db, name, query, args) {
    const probe = await stage(db, name);
    let snapshots;
    await assert.rejects(rpc(db, 'authenticated', owner, name, query, args, probe), error => {
        assert.equal(error.code, 'PBA01', error.message);
        snapshots = JSON.parse(error.detail);
        return true;
    });
    return { probe, snapshots };
}

function submitted(snapshots, decisions) {
    return Object.fromEntries(snapshots.map((snapshot, index) => [
        snapshot.taskId + ':' + snapshot.version,
        {
            snapshot,
            decision: {
                firedRules: snapshot.rules.map(rule => rule.id),
                notifications: snapshot.rules.filter(rule => rule.action === 'notify_manager').map(rule => rule.id),
                ...decisions[index]
            }
        }
    ]));
}

async function validate() {
    const db = await createFixture();
    try {
        await assert.rejects(rpc(db, 'authenticated', owner, 'stage_task_automation', stageSql,
            [owner,'move_task_atomic',null,null]), { code: '42501' });
        const change = [first, 'review', 0];
        const firstProbe = await observe(db, 'move_task_atomic', move, change);
        assert.equal((await state(db, first)).status, 'todo');
        assert.equal((await state(db, mirrored)).status, 'todo');
        assert.equal(await count(db, 'notifications'), 0);
        assert.equal(await count(db, 'activity_log'), 0);

        const firstPlan = submitted(firstProbe.snapshots, [{ stage: 'testing', priority: 'high' }]);
        const wrongScope = await stage(db, 'move_task_atomic', firstPlan, firstProbe.probe);
        await assert.rejects(rpc(db, 'authenticated', outsider, 'move_task_atomic', move, change, wrongScope), /permissão/);
        await assert.rejects(rpc(db, 'authenticated', owner, 'outra_operacao', move, change, wrongScope), { code: 'PBA02' });

        await db.query("update public.automations set action_payload='critical' where title='Etapa prioriza'");
        await assert.rejects(rpc(db, 'authenticated', owner, 'move_task_atomic', move, change, wrongScope), { code: 'PBA02' });
        assert.equal((await state(db,first)).status,'todo');
        assert.equal(await count(db,'notifications'),0);
        await db.query("update public.automations set action_payload='high' where title='Etapa prioriza'");

        const next = await observe(db, 'move_task_atomic', move, change);
        const moveToken = await stage(db, 'move_task_atomic', submitted(next.snapshots,
            [{ stage: 'testing', priority: 'high' }]), next.probe);
        await rpc(db, 'authenticated', owner, 'move_task_atomic', move, change, moveToken);
        assert.equal((await state(db,first)).status, 'testing');
        assert.equal((await state(db,first)).priority, 'high');
        assert.equal((await state(db,mirrored)).status, 'testing');
        assert.equal((await state(db,mirrored)).priority, 'low');
        assert.equal(await count(db,'notifications'), 1);
        assert.equal(await count(db,'activity_log'), 3);
        await assert.rejects(rpc(db, 'authenticated',owner,'move_task_atomic',move,change,moveToken), { code: 'PBA02' });

        const bulkArgs = [board,[second,first],'priority',null,null,null,'critical'];
        const candidateBatch = await observe(db,'bulk_manage_tasks',batch,bulkArgs);
        assert.equal(candidateBatch.snapshots.length,2);
        const plans = submitted(candidateBatch.snapshots,[{ assignee },{ assignee }]);
        const bulkToken = await stage(db,'bulk_manage_tasks',plans,candidateBatch.probe);
        await rpc(db,'authenticated',owner,'bulk_manage_tasks',batch,bulkArgs,bulkToken);
        assert.equal((await state(db,first)).assigned_to,assignee);
        assert.equal((await state(db,second)).assigned_to,assignee);

        const gridArgs = [second,(await state(db,second)).row_version,'responsible',owner];
        const candidateGrid = await observe(db,'edit_grid_activity',grid,gridArgs);
        const tomorrow = new Date(candidateGrid.snapshots[0].today + 'T00:00:00Z');
        tomorrow.setUTCDate(tomorrow.getUTCDate() + 2);
        const gridToken = await stage(db,'edit_grid_activity',
            submitted(candidateGrid.snapshots,[{ dueDate: tomorrow.toISOString().slice(0,10) }]),candidateGrid.probe);
        await rpc(db,'authenticated',owner,'edit_grid_activity',grid,gridArgs,gridToken);
        assert.equal((await state(db,second)).due_date.toISOString(),tomorrow.toISOString());

        await rpc(db,'authenticated',owner,'move_task_atomic',move,[first,'review',0]);
        assert.equal((await state(db,first)).status,'testing');
        assert.equal(await count(db,'notifications'),1);

        const newTasks = Array.from({ length: 500 }, randomUUID);
        await db.query(`insert into public.tasks(id,board_id,title,status,priority)
          select id,$2,'Lote de 500','todo','low' from unnest($1::uuid[]) as id`, [newTasks,board]);
        const largeInput = [board,newTasks,'priority',null,null,null,'critical'];
        const large = await observe(db,'bulk_manage_tasks',batch,largeInput);
        assert.equal(large.snapshots.length,500);
        const completePlan = submitted(large.snapshots,large.snapshots.map(() => ({ assignee })));
        const incomplete = { ...completePlan };
        delete incomplete[Object.keys(incomplete).at(-1)];
        const rejected = await stage(db,'bulk_manage_tasks',incomplete,large.probe);
        await assert.rejects(rpc(db,'authenticated',owner,'bulk_manage_tasks',batch,largeInput,rejected), { code: 'PBA02' });
        assert.equal((await db.query("select count(*)::int as n from public.tasks where id=any($1) and row_version=1",
            [newTasks])).rows[0].n,500);
        const largeToken = await stage(db,'bulk_manage_tasks',completePlan,rejected);
        await rpc(db,'authenticated',owner,'bulk_manage_tasks',batch,largeInput,largeToken);
        assert.equal((await db.query("select count(*)::int as n from public.tasks where id=any($1) and assigned_to=$2",
            [newTasks,assignee])).rows[0].n,500);
        console.log('PASS lote de 500 com rollback integral quando falta um plano');

        console.log('PASS rollback, privilégio, escopo, plano obsoleto, execução única, grade, lote, espelhamento e SQL legado');
    } finally {
        await db.close();
    }
}

module.exports = { createFixture, rpc, state, count, stageSql, move, batch, grid, ids: { owner, outsider, assignee, board, first, second, mirrored } };
if (require.main === module)
    validate().catch(error => { console.error(error); process.exitCode = 1; });
