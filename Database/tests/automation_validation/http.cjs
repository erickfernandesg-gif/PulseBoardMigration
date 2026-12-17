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
        const path = new URL(request.url, 'http://127.0.0.1').pathname;
        const reply = (status, payload) =>
            response.writeHead(status, { 'content-type': 'application/json' }).end(JSON.stringify(payload));
        try {
            if (path === '/auth/v1/token') return reply(200, session);
            if (path === '/auth/v1/user') return reply(200, sessionUser);
            const token = request.headers['x-pulseboard-automation-token'];
            if (path === '/rest/v1/profiles' || path === '/rest/v1/boards') {
                const table = path.split('/').at(-1);
                const rows = (await db.query('select * from public.' + table + ' where id=$1', [table === 'profiles' ? owner : board])).rows;
                return reply(200, request.headers.accept?.includes('vnd.pgrst.object') ? rows[0] : rows);
            }
            if (path === '/rest/v1/notification_preferences') return reply(200, []);
            if (path === '/rest/v1/tasks') {
                const taskId = new URL(request.url,'http://127.0.0.1').searchParams.get('id')?.slice(3);
                const rows = (await db.query('select * from public.tasks where id=$1',[taskId])).rows;
                return reply(200, request.headers.accept?.includes('vnd.pgrst.object') ? rows[0] : rows);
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
        console.log('PASS nova avaliação após conflito de regra, com um único resultado gravado');
        console.log('PASS Kanban, ação em massa, edição da tarefa e grade com login, antiforgery, plano em C# e gravação transacional');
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
