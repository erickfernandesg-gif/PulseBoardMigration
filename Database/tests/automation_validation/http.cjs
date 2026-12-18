const assert = require('node:assert/strict');
const { mkdtempSync, rmSync } = require('node:fs');
const { join } = require('node:path');
const { tmpdir } = require('node:os');
const { spawn } = require('node:child_process');
const { randomUUID } = require('node:crypto');
const http = require('node:http');
const fixture = require('./validate.cjs');

const root = join(__dirname, '../../..');
const { owner, outsider, assignee, board, first, second, mirrored } = fixture.ids;
const serviceKey = 'sb_secret_' + randomUUID();
const appKeys = mkdtempSync(join(tmpdir(), 'pulseboard-automation-test-'));
const sessionUser = {
    id: owner, aud: 'authenticated', role: 'authenticated', email: 'gestor@example.invalid',
    app_metadata: { provider: 'email', providers: ['email'] }, user_metadata: {},
    confirmed_at: new Date().toISOString(), email_confirmed_at: new Date().toISOString(),
    created_at: new Date().toISOString()
};
const jwtPart = value => Buffer.from(JSON.stringify(value)).toString('base64url');
const accessToken = [jwtPart({ alg: 'HS256', typ: 'JWT' }), jwtPart({
    sub: owner, aud: 'authenticated', role: 'authenticated', exp: Math.floor(Date.now() / 1000) + 3600
}), 'fixture'].join('.');
const session = {
    access_token: accessToken, token_type: 'bearer', expires_in: 3600,
    refresh_token: randomUUID(), user: sessionUser
};

const methods = {
    move_task_atomic: [fixture.move, ['p_task_id','p_new_status','p_position']],
    bulk_manage_tasks: [fixture.batch, ['p_board_id','p_task_ids','p_action','p_assigned_to','p_status','p_due_date','p_priority']],
    edit_grid_activity: [fixture.grid, ['p_id','p_version','p_field','p_value']],
    update_task_with_sla_plan: [
        'select public.update_task_with_sla_plan($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17,$18,$19)',
        ['p_task_id','p_expected_version','p_title','p_description','p_status','p_priority','p_start_date','p_due_date',
            'p_assigned_to','p_client_id','p_target_month','p_estimated_minutes','p_sla_minutes','p_planned_value',
            'p_custom_fields','p_is_blocked','p_blocker_reason','p_collaborator_ids','p_sla_due_at']
    ]
};

async function readRequest(request) {
    let body = '';
    for await (const chunk of request) body += chunk;
    return JSON.parse(body);
}

function createGateway(db, trace, control) {
    return http.createServer(async (request, response) => {
        const { pathname: path, searchParams } = new URL(request.url, 'http://127.0.0.1');
        const reply = (status, payload) =>
            response.writeHead(status, { 'content-type': 'application/json' }).end(JSON.stringify(payload));
        try {
            if (path === '/auth/v1/token') return reply(200, session);
            if (path === '/auth/v1/user') return reply(200, sessionUser);
            const token = request.headers['x-pulseboard-automation-token'];
            if (path === '/rest/v1/profiles' || path === '/rest/v1/boards') {
                const table = path.split('/').at(-1);
                const id = searchParams.get('id')?.slice(3) || (table === 'profiles' ? owner : board);
                const rows = (await db.query('select * from public.' + table + ' where id=$1', [id])).rows;
                return reply(200, request.headers.accept?.includes('vnd.pgrst.object') ? rows[0] : rows);
            }
            if (path === '/rest/v1/notification_preferences') return reply(200, []);
            if (path === '/rest/v1/tasks') {
                const taskId = searchParams.get('id')?.slice(3);
                if (control.workflow?.task.id === taskId && request.method === 'GET') {
                    const row = control.workflow.task;
                    return reply(200, request.headers.accept?.includes('vnd.pgrst.object') ? row : [row]);
                }
                if (request.method === 'PATCH') {
                    assert.equal(request.headers.authorization, 'Bearer ' + accessToken);
                    assert.equal(request.headers.apikey, 'sb_publishable_fixture');
                    assert.match(request.headers.prefer, /return=representation/);
                    assert.equal(token, undefined);
                    assert.match(searchParams.get('id'), /^eq\.[0-9a-f-]+$/);
                    assert.match(searchParams.get('row_version'), /^eq\.\d+$/);
                    assert.equal(searchParams.get('archived_at'), 'is.null');
                    assert.equal(searchParams.get('select'), 'row_version');

                    const body = await readRequest(request);
                    const keys = Object.keys(body);
                    assert.equal(keys.length, 1);
                    const field = keys[0];
                    assert.ok(['start_date', 'due_date'].includes(field));
                    trace.push({ name: 'patch_task_date' });
                    try {
                        const rows = await fixture.rpc(db, 'authenticated', owner, 'tasks',
                            `update public.tasks set ${field}=$3
                             where id=$1 and row_version=$2 and archived_at is null returning row_version`,
                            [taskId, searchParams.get('row_version').slice(3), body[field]]);
                        return reply(200, rows);
                    } catch (error) {
                        return reply(400, { code: error.code, message: error.message });
                    }
                }
                const rows = (await db.query('select * from public.tasks where id=$1',[taskId])).rows;
                return reply(200, request.headers.accept?.includes('vnd.pgrst.object') ? rows[0] : rows);
            }
            if (control.workflow && path === '/rest/v1/task_assignments') {
                assert.equal(searchParams.get('task_id'), 'eq.' + control.workflow.task.id);
                return reply(200, control.workflow.history);
            }
            const name = path.split('/').at(-1);
            const body = await readRequest(request);
            if (name === 'stage_task_automation') {
                assert.equal(request.headers.apikey, serviceKey);
                assert.equal(request.headers.authorization, undefined);
                assert.equal(body.p_actor, owner);
                assert.equal(token, undefined);
                const rows = await fixture.rpc(db, 'service_role', null, name, fixture.stageSql,
                    [body.p_actor,body.p_rpc,body.p_plan,body.p_replace]);
                trace.push({ name, plan: body.p_plan ? JSON.parse(body.p_plan) : null });
                if (control.changeBeforeReplay && body.p_plan && body.p_rpc === "move_task_atomic") {
                    control.changeBeforeReplay = false;
                    await db.query("update public.automations set action_payload='medium' where title='Etapa prioriza'");
                }
                return reply(200, rows[0].token);
            }

            assert.equal(request.headers.authorization, 'Bearer ' + accessToken);
            assert.match(token, /^[0-9a-f-]+$/);
            if (control.workflow && ['persist_task_handoff_plan','persist_task_test_return_plan'].includes(name)) {
                trace.push({ name, workflowPlan: body });
                return reply(200, null);
            }
            const [query, keys] = methods[name];
            const entry = { name };
            trace.push(entry);
            try {
                const rows = await fixture.rpc(db, 'authenticated', owner, name, query, keys.map(key => body[key]), token);
                return reply(200, Object.values(rows[0])[0]);
            } catch (error) {
                entry.code = error.code;
                return reply(400, { code: error.code, details: error.detail, message: error.message });
            }
        } catch (error) {
            console.error('Gateway da validação:', error.message);
            reply(500, { message: 'Falha no gateway de teste.' });
        }
    });
}

async function startApp(api) {
    const app = spawn('dotnet', [join(root,'bin/Release/net7.0/PulseBoardMigration.dll')], {
        cwd: root, windowsHide: true, env: {
            ...process.env, DOTNET_ENVIRONMENT: 'Production', ASPNETCORE_ENVIRONMENT: 'Production',
            ASPNETCORE_URLS: 'http://127.0.0.1:0', NO_PROXY: '127.0.0.1', DataProtection__KeysPath: appKeys,
            Supabase__Url: 'http://127.0.0.1:' + api.address().port, Supabase__ServiceRoleKey: serviceKey,
            Supabase__AnonKey: 'sb_publishable_fixture', TaskAutomations__UseCSharp: 'true',
            SlaJob__RunInProcess: 'false', DueReminders__RunInProcess: 'false',
            BudgetAlerts__RunInProcess: 'false', RecurringTasks__RunInProcess: 'false'
        }
    });
    let logs = '';
    const origin = await new Promise((resolve, reject) => {
        const timeout = setTimeout(() => reject(Error('A aplicação não iniciou: ' + logs)), 12000);
        const check = chunk => {
            logs += chunk;
            const match = logs.match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)/);
            if (match) { clearTimeout(timeout); resolve(match[1]); }
        };
        app.stdout.on('data', check);
        app.stderr.on('data', check);
        app.once('exit', code => { clearTimeout(timeout); reject(Error('Aplicação terminou: ' + code + ' ' + logs)); });
    });
    return { app, origin, logs: () => logs };
}

function browser(origin) {
    const cookies = new Map();
    async function request(path, options = {}) {
        const response = await fetch(origin + path, {
            ...options, redirect: 'manual', headers: { ...options.headers,
                cookie: [...cookies.entries()].map(([name,value]) => name + '=' + value).join('; ') }
        });
        for (const header of response.headers.getSetCookie()) {
            const name = header.slice(0,header.indexOf('='));
            cookies.set(name,header.slice(header.indexOf('=')+1,header.indexOf(';')));
        }
        return response;
    }
    return {
        async token(path) {
            const response = await request(path);
            assert.equal(response.status,200,path);
            const input = (await response.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/);
            assert.ok(input,path);
            return input[1];
        },
        post(path, params, token) {
            const body = new URLSearchParams(params);
            if (token) body.set('__RequestVerificationToken',token);
            return request(path,{ method:'POST',body });
        }
    };
}

async function verifyGridDateEdits(web, token, db, trace) {
    const task = randomUUID();
    const archivedTask = randomUUID();
    await db.query(`insert into public.tasks(id,board_id,title,status,priority,archived_at)
        values ($1,$3,'Datas','todo','low',null),($2,$3,'Arquivada','todo','low',now())`, [task, archivedTask, board]);
    const save = (id, version, field, value, antiforgery = token) =>
        web.post('/Activities/Save', { id, version, field, value }, antiforgery);
    const read = async id => (await db.query(
        'select start_date,due_date,row_version from public.tasks where id=$1', [id])).rows[0];
    const traceStart = trace.length;
    assert.equal((await save(task, 1, 'start', '2026-12-15', '')).status, 400);
    assert.equal((await save(task, 0, 'start', '2026-12-15')).status, 400);
    assert.equal((await save(task, 1, 'start', '2026-02-30')).status, 400);
    assert.equal(trace.length, traceStart);

    const start = await save(task, 1, 'start', '2026-12-15');
    assert.equal(start.status, 200, start.ok ? '' : await start.text());
    assert.deepEqual(await start.json(), { version:'2' });
    assert.equal(new Date((await read(task)).start_date).toISOString(), '2026-12-15T03:00:00.000Z');

    const stale = await save(task, 1, 'start', '2026-12-16');
    assert.equal(stale.status, 400);
    assert.match(await stale.text(), /Atualize a página/);
    const invalidEnd = await save(task, 2, 'end', '2026-12-14');
    assert.equal(invalidEnd.status, 400);
    assert.match(await invalidEnd.text(), /prazo não pode ser anterior/);
    assert.equal(Number((await read(task)).row_version), 2);
    assert.equal((await read(task)).due_date, null);

    const end = await save(task, 2, 'end', '2026-12-17');
    assert.equal(end.status, 200, end.ok ? '' : await end.text());
    assert.deepEqual(await end.json(), { version:'3' });
    assert.equal(new Date((await read(task)).due_date).toISOString(), '2026-12-17T03:00:00.000Z');
    const clear = await save(task, 3, 'end', '');
    assert.equal(clear.status, 200, clear.ok ? '' : await clear.text());
    assert.deepEqual(await clear.json(), { version:'4' });
    assert.equal((await read(task)).due_date, null);

    const other = await read(mirrored);
    const forbidden = await save(mirrored, other.row_version, 'start', '2026-12-15');
    assert.equal(forbidden.status, 400);
    assert.deepEqual(await read(mirrored), other);
    assert.equal((await save(archivedTask, 1, 'start', '2026-12-15')).status, 400);
    assert.equal((await read(archivedTask)).start_date, null);
    assert.ok(trace.slice(traceStart).every(entry => entry.name === 'patch_task_date'));
}

async function verifyWorkflowPlans(web, token, trace, control) {
    const taskId = randomUUID();
    const active = randomUUID();
    const previous = randomUUID();
    const day = '2026-12-17T15:00:00Z';
    control.workflow = {
        task: { id:taskId, board_id:board, title:'Teste de repasse', row_version:25,
            status:'review', assigned_to:owner, estimated_minutes:40, custom_fields:{} },
        history: [{ id:active, task_id:taskId, to_user_id:owner, status:'accepted', created_at:day }]
    };
    const handoff = await web.post('/Work/Handoff', {
        taskId, toUserId:assignee, stage:'testing', estimatedMinutes:20, notes:'Orientação'
    }, token);
    assert.equal(handoff.status,200, handoff.ok ? '' : await handoff.text());
    assert.equal(trace.at(-1).name,'persist_task_handoff_plan');
    assert.equal(trace.at(-1).workflowPlan.p_previous_assignment,active);
    assert.equal(trace.at(-1).workflowPlan.p_operation,'handoff');
    assert.equal(trace.at(-1).workflowPlan.p_estimated_minutes,20);

    const test = await web.post('/Work/Handoff', {
        taskId, toUserId:assignee, stage:'testing', sendForTesting:'true',
        notes:'Testar fluxo', acceptanceCriteria:'Verificar retorno'
    }, token);
    assert.equal(test.status,200,test.ok ? '' : await test.text());
    assert.equal(trace.at(-1).workflowPlan.p_operation,'test');
    assert.equal(trace.at(-1).workflowPlan.p_test_origin_stage,'review');
    assert.equal(trace.at(-1).workflowPlan.p_notes,'Testar fluxo\n\nVerificar retorno');

    const question = await web.post('/Work/ReturnWithQuestion', {taskId,toUserId:assignee,question:'Pode conferir?'},token);
    assert.equal(question.status,200,question.ok ? '' : await question.text());
    assert.equal(trace.at(-1).workflowPlan.p_operation,'question');
    assert.equal(trace.at(-1).workflowPlan.p_stage,'review');
    assert.equal(trace.at(-1).workflowPlan.p_notes,'Pode conferir?');

    control.workflow.task.custom_fields = { testing:{assignment:active,development:'review'} };
    control.workflow.task.status = 'testing';
    control.workflow.history[0].from_user_id = assignee;
    control.workflow.history[0].return_to_assignment_id = previous;
    control.workflow.history.push({ id:previous, task_id:taskId, to_user_id:assignee,
        status:'completed', created_at:'2026-12-17T14:00:00Z' });
    const invalidTraceLength = trace.length;
    const invalid = await web.post('/Work/FinishTesting', {taskId,assignmentId:active,result:'return'},token);
    assert.equal(invalid.status,302);
    assert.equal(trace.length,invalidTraceLength);

    const result = await web.post('/Work/FinishTesting', {
        taskId, assignmentId:active, result:'return', note:'Ajustar total',returnUrl:'/Boards/Details/'+board
    }, token);
    assert.equal(result.status,302);
    assert.equal(result.headers.get('location'),'/Boards/Details/'+board);
    const { name, workflowPlan } = trace.at(-1);
    assert.equal(name,'persist_task_test_return_plan');
    assert.equal(workflowPlan.p_previous_assignment,previous);
    assert.equal(workflowPlan.p_return_to,assignee);
    assert.equal(workflowPlan.p_origin_stage,'review');
    assert.equal(workflowPlan.p_workflow_state,'changes_requested');
    assert.equal(workflowPlan.p_message,'Teste com correções necessárias.\nAjustar total');
}

async function main() {
    const db = await fixture.createFixture();
    const trace = [];
    const control = { changeBeforeReplay: false };
    const api = createGateway(db, trace, control);
    let state;
    try {
        await new Promise(resolve => api.listen(0,'127.0.0.1',resolve));
        state = await startApp(api);
        const web = browser(state.origin);
        const login = await web.post('/Auth/Login', { email: sessionUser.email, password: 'fixture-password' },
            await web.token('/Auth/Login'));
        assert.equal(login.status,302,(await login.text()).slice(0,500));
        const token = await web.token('/Settings');
        assert.equal((await web.post('/Boards/MoveTask', { taskId:first,newColumnId:'review' })).status,400);
        assert.equal(trace.length,0);
        const response = await web.post('/Boards/MoveTask', { taskId:first,newColumnId:'review' },token);
        const result = await response.text();
        assert.equal(response.status,200,result);
        assert.equal(JSON.parse(result).success,true,result);
        assert.equal((await fixture.state(db,first)).priority,'high');
        assert.equal((await fixture.state(db,mirrored)).status,'testing');
        assert.equal(await fixture.count(db,'notifications'),1);

        const batch = await web.post('/BoardOperations/Bulk', [
            ['boardId',board],['taskIds',first],['taskIds',second],['action','priority'],['priority','critical']
        ], token);
        assert.equal(batch.status,200,await batch.text());
        assert.equal((await fixture.state(db,first)).assigned_to,assignee);
        assert.equal((await fixture.state(db,second)).assigned_to,assignee);

        const version = (await fixture.state(db,second)).row_version;
        const grid = await web.post('/Activities/Save', { id:second, version, field:'responsible', value:owner },token);
        assert.equal(grid.status,200,await grid.text());
        assert.ok((await fixture.state(db,second)).due_date);
        await db.query("update public.tasks set custom_fields=jsonb_build_object('existing','preservado') where id=$1", [first]);
        const modalVersion = (await fixture.state(db,first)).row_version;
        const modal = await web.post('/Boards/UpdateTask', {
            taskId:first, boardId:board, expectedVersion:modalVersion, title:'Editada',
            columnId:'review', priority:'low', assignedTo:assignee, collaboratorIds:owner, activityProject:'Suporte'
        }, token);
        assert.equal(modal.status,200,await modal.text());
        assert.equal((await fixture.state(db,first)).priority,'high');
        const edited = (await db.query(`select t.title,c.user_id from public.tasks t join public.task_collaborators c
            on c.task_id=t.id where t.id=$1`,[first])).rows[0];
        assert.deepEqual(edited,{ title:'Editada', user_id:owner });
        const fields = (await db.query('select custom_fields from public.tasks where id=$1',[first])).rows[0].custom_fields;
        assert.deepEqual(fields,{existing:'preservado',activity_project:'Suporte'});

        for (const name of Object.keys(methods)) assert.deepEqual(
            trace.filter(entry => entry.name === name).map(entry => entry.code ?? null), ['PBA01',null]);
        control.changeBeforeReplay = true;
        const traceStart = trace.length;
        const concurrent = await web.post('/Boards/MoveTask', { taskId:second,newColumnId:'review' },token);
        assert.equal(concurrent.status,200,await concurrent.text());
        assert.equal((await fixture.state(db,second)).priority,'medium');
        assert.deepEqual(trace.slice(traceStart).filter(entry => entry.name === 'move_task_atomic')
            .map(entry => entry.code ?? null), ['PBA01','PBA02','PBA01',null]);
        await verifyGridDateEdits(web, token, db, trace);
        await verifyWorkflowPlans(web, token, trace, control);
        console.log('PASS nova avaliação após conflito de regra, com um único resultado gravado');
        console.log('PASS Kanban, ação em massa, edição da tarefa e grade com login, antiforgery, plano em C# e gravação transacional');
        console.log('PASS edição de datas sem nova RPC, com sessão, RLS, antiforgery, versão, fuso e validação do intervalo');
        console.log('PASS rotas MVC de repasse, dúvida, início e resultado de teste enviam os planos calculados em C#');
    } catch (error) {
        console.error(state?.logs());
        throw error;
    } finally {
        if (state?.app.exitCode === null && state?.app.signalCode === null) {
            const closed = new Promise(resolve => state.app.once('close',resolve));
            state.app.kill();
            await closed;
        }
        if (api.listening) await new Promise(resolve => api.close(resolve));
        await db.close();
        rmSync(appKeys, { recursive: true, force: true });
    }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
