# Operação e validação

## Desenvolvimento

- O projeto web e os testes têm alvo `net7.0`. O Dockerfile usa SDK e runtime 7.0. Use um SDK compatível e runtime ASP.NET Core 7 para execução local. O SDK pode sinalizar que o alvo saiu de suporte.
- O [README](../README.md) mostra a configuração do Supabase em `appsettings.Local.json`. Mantenha o arquivo junto à aplicação nos ambientes que usam configuração em JSON. O arquivo fica fora do Git, do contexto Docker e do pacote de publicação. O arquivo sobrepõe User Secrets. As variáveis `Supabase__Url`, `Supabase__AnonKey` e `Supabase__ServiceRoleKey` e os argumentos de linha de comando têm prioridade. Configure o Supabase de teste com os contratos documentados em [banco de dados](banco.md).
- Restaure com `dotnet restore PulseBoardMigration.sln` e execute com `dotnet run --project PulseBoardMigration.csproj`. Endereço e ambiente local podem ser selecionados em `Properties/launchSettings.json`. Use `GET /health` para verificar o processo web.
- O Git ignora `supabase/.temp/cli-latest`, cache local da consulta de versão do Supabase CLI.
- O Cronograma carrega o DHTMLX Gantt Community 10.1.0 de `wwwroot/lib/dhtmlx-gantt/`, junto da licença MIT. Para atualizar, use o pacote versionado `dhtmlx-gantt` do npm como fonte e copie `codebase/dhtmlxgantt.js`, `codebase/dhtmlxgantt.css` e `LICENSE.md`. O JS distribuído omite a referência ao mapa de origem. A aplicação continua sem etapa de build Node.js.

## Testes conforme a área

| Verificação | Como executar ou localizar |
|---|---|
| Build e testes sem Supabase real | `dotnet test PulseBoardMigration.sln --filter "FullyQualifiedName!~LivePilotSmokeTests"` |
| Regras de domínio | `PulseBoardMigration.Tests/WorkRulesTests.cs` cobre capacidade, planejamento, faturamento e caminho crítico. |
| Meu trabalho | `PulseBoardMigration.Tests/MyWorkViewModelTests.cs` cobre o agrupamento das tarefas. |
| Sessão | `PulseBoardMigration.Tests/SessionSecurityTests.cs` cobre rejeição e atualização de identidade e claims. |
| Fluxo HTTP real | `PulseBoardMigration.Tests/LivePilotSmokeTests.cs` exige servidor web e Supabase de teste. Só é habilitado com `PULSEBOARD_RUN_LIVE_TESTS=1` e aceita `PULSEBOARD_TEST_URL` (padrão `http://127.0.0.1:5217`). Cria identidade e projeto descartáveis usando a chave de serviço, com limpeza ao final. |
| Fluxo HTTP de aceite e teste | `PulseBoardMigration.Tests/AcceptanceLiveUiTests.cs` usa `PULSEBOARD_RUN_ACCEPTANCE_LIVE=1` e `PULSEBOARD_TEST_URL` (padrão `http://127.0.0.1:5219`). Cria usuários e projeto temporários e remove seus IDs ao final. Exige chave de serviço válida; não executa na suíte padrão. |
| Fluxo SQL transacional | `Database/tests/acceptance_live_rollback.sql` testa RLS e aprovação/devolução com registros descartáveis em uma transação que termina em rollback. Usa perfis ativos existentes apenas para assumir identidades durante a transação; não registra dados ao concluir. |
| Retorno de repasses | `Database/tests/handoff_return_live_rollback.sql` exercita dois repasses, retorno aberto aos executores anteriores e conclusão final, com rollback. Execute também a regressão de teste para confirmar que a aprovação da rodada permanece independente. |
| Persistência de repasse e testes em C# | Em PostgreSQL descartável, execute `node Database/tests/acceptance_validation/validate.cjs` para testar a migração `20261217214243_persist_task_handoff_and_test_plans.sql`, incluindo versão, vínculo de retorno, executor e automação. Com a aplicação compilada em Release, `node Database/tests/automation_validation/http.cjs` verifica os planos enviados pelas ações MVC com sessão e antiforgery. |
| Plano de conclusão | `TaskCompletionRulesTests.cs` testa a decisão C#. `Database/tests/handoff_plan_live_rollback.sql` valida a execução transacional do plano, inclusive versão antiga e cadeia de retornos, com rollback. A regressão local em `acceptance_validation` também cobre planos adulterados. |
| Regressão de banco | `Database/tests/pilot_regression.sql` é um teste histórico que pressupõe aceite e aprovação de entrega. Precisa ser adaptado antes de ser usado com a migração de remoção desses fluxos. |
| Edição de datas | Compile em Release e execute `node Database/tests/automation_validation/http.cjs` com o PostgreSQL descartável abaixo. A rota autenticada valida início, fim e limpeza da data, antiforgery, intervalo, tarefa arquivada, tentativa fora do escopo e versão antiga. |
| Migração de aceite, teste e escopo | `npm install --prefix "$env:TEMP\pulseboard-isolated-validation" @electric-sql/pglite@0.6.3` e `node Database/tests/acceptance_validation/validate.cjs`. Usa PostgreSQL descartável em memória e cópias das funções indicadas nos arquivos JSON da pasta, com tabelas simplificadas e algumas dependências simuladas. Verifica transições, integridade e políticas selecionadas; não substitui Supabase completo, login HTTP ou teste visual. Atualize e confira as definições quando houver mudanças no banco de origem. |
| Interface | Use a tela e o papel reais do fluxo alterado. Em ações AJAX, verifique payload, antiforgery, resposta e estado exibido. Em permissões, verifique um acesso permitido e um acesso negado por escopo. |

## Render

Antes de integrar uma versão de aplicação, compare seus contratos com o esquema do destino. Os casos verificados em 17/12/2026, incluindo funções ausentes para gravação de datas, repasse, testes e faturamento, estão na [auditoria técnica](auditoria.md).

Em novos ambientes, aplique `20261217204340_boards_catalog_visibility.sql` antes de publicar a versão que usa a lista ampliada de projetos. A migração já está instalada no Supabase PulseBoard sob a versão `20261217204839_boards_catalog_visibility`. Após publicar a aplicação correspondente, valide em `/Boards` um usuário sem vínculo com um projeto ativo e outro arquivado. Ambos devem aparecer. Confira que o detalhe de um projeto fora do escopo continua sujeito às permissões existentes.

`render.yaml` descreve um serviço Docker de teste, com ambiente `Staging`, gatilho por commit e health check em `/health`. O container publica na porta `10000` e roda como usuário sem privilégios administrativos. As chaves de Data Protection ficam em `App_Data/keys` por padrão. Ao usar volume persistente, a configuração `DataProtection__KeysPath` aponta para o diretório montado.

## Atualização do mapa

| Mudança entregue | Documentação a revisar no mesmo diff |
|---|---|
| Controller, rota, serviço, model, view ou JavaScript | Responsabilidade e dependências em [componentes](componentes.md). |
| Regra, permissão, estado da tarefa, integração ou comportamento visível | [Fluxos e regras](fluxos.md) e o [manual do sistema](../MANUAL_DO_SISTEMA.md) se o uso mudar. |
| Tabela, migração, RPC, política, trigger, cron ou Storage | [Banco de dados](banco.md) e [Database/README.md](../Database/README.md) se a instalação ou a aplicação das migrações mudar. |
| Configuração, testes, execução ou deploy | Este guia e o [README](../README.md) conforme o impacto. |

Se uma mudança atravessar áreas, confira todas as entradas afetadas. Registre a nova responsabilidade, regra ou procedimento na seção correspondente e retire orientações obsoletas.

Em 11/12/2026 a migração de remoção de aceite foi aplicada ao Supabase PulseBoard e o teste SQL transacional passou. A aplicação alterada ainda não foi publicada; a interface antiga pode exibir ações que o banco já não aceita. A tentativa do teste HTTP local foi bloqueada porque a chave administrativa local não é reconhecida. Corrija a configuração segura e execute-o antes da validação de interface.

A remoção dos pré-requisitos internos foi validada em transação com rollback antes da migração `20261215115414` no PulseBoard; o histórico fica privado e os vínculos entre projetos permanecem. Após atualizar a aplicação, teste também a tela de detalhes e as ações de teste com sessão autenticada.

Para publicar o SLA por atividade, instale primeiro `20261215122412_activity_support_sla.sql` e valide com registros temporários e rollback o cadastro, mudança de prazo, novos alertas, fim de semana, feriado e escopo. Publique depois a aplicação e teste as duas grades com sessão autenticada. A migração permanece pendente no ambiente atual.

A migração para C# mantém o cálculo do prazo e as decisões de alerta na aplicação. O cron SQL atual permanece ativo durante a validação do executor no servidor próprio. A instância que hospeda o executor precisa permanecer ativa mesmo sem tráfego.

A RPC `apply_sla_alert_plan` está instalada no Supabase PulseBoard. Na validação isolada do executor, use uma atividade descartável com prazo que inclua microssegundos. Inicie o PulseBoard sem enviar requisições ao aplicativo e confirme que o serviço grava um alerta. Reinicie com os mesmos dados e verifique que há apenas uma notificação para a tarefa, o nível e a revisão. A validação no servidor próprio também exige que a credencial de serviço passe em `sla_worker_probe`.

O endpoint local `/internal/jobs/sla` recusa requisições sem `SlaJob:Token` de pelo menos 32 caracteres; o workflow local usa o segredo GitHub `SLA_JOB_TOKEN`. Nenhum segredo foi configurado, e não se deve publicar o workflow ou desligar o cron antigo antes de validar a migração, a transição e a execução autenticada. O GitHub pode atrasar agendamentos e desativá-los após inatividade do repositório; monitore falhas e execuções.

`20261215124431_sla_deadline_plan.sql` altera o gatilho para aceitar o prazo calculado em C#. A edição normal da atividade usa a RPC incluída nessa migração. A RPC `apply_sla_deadline_plan` está presente no Supabase PulseBoard.

No servidor próprio, habilite `SlaJob__RunInProcess=true` em uma instância do PulseBoard. O processo verifica o SLA ao iniciar e aguarda 15 minutos após cada tentativa. Configure o serviço para iniciar automaticamente e permanecer ativo sem tráfego. Enquanto usar Supabase, disponibilize uma `Supabase__ServiceRoleKey` válida somente no servidor. Confira nos logs a execução e valide um alerta de teste antes de desativar o cron SQL de SLA. Mantenha o workflow de SLA do GitHub desativado nessa modalidade. O registro diário de atividade do Supabase é separado.

## Lembretes de vencimento em C#

Aplique `20261215140000_due_reminder_plans.sql` primeiro no Supabase de teste. Configure `Supabase__ServiceRoleKey` somente no servidor e verifique as duas RPCs antes de habilitar a geração em C#.

- `DueReminders__UseCSharpInNotifications=true` habilita a geração em C# ao carregar a central. A aplicação restringe a geração ao usuário autenticado. Com a opção ausente ou desabilitada, a central usa a RPC legada.
- `DueReminders__RunInProcess=true` habilita o executor em uma instância persistente. Ele executa ao iniciar e aguarda dez minutos entre tentativas. A opção é independente da central e vem desabilitada.
- Valide uma atividade atrasada e uma próxima do prazo, incluindo um vencimento com microssegundos. Confirme o destinatário, o tipo, o bloqueio de versões obsoletas e o respeito às preferências. Reinicie o processo e confirme que a mesma combinação de tipo, pessoa, tarefa e dia em Brasília gera só uma notificação. Repita com uma notificação já gerada pelo SQL.

O cron `pulseboard-operational-alerts` também gera alertas de orçamento e permanece ativo nesta etapa. Os crons de SLA e recorrências são separados.

## Recorrências, orçamento e planos transacionais

Em 18/12/2026, os contratos de repasse e teste foram verificados no Supabase
com transações revertidas. A validação cobriu RLS, repasses encadeados,
conclusão, início de teste e retorno após aprovação pelas novas RPCs. As
permissões das 16 funções adicionadas também foram conferidas. Faturamento,
lembretes, recorrências, orçamento e automações continuam com validação funcional
hospedada pendente. Os crons de SLA, recorrências e alertas operacionais estavam
ativos, e suas últimas execuções registradas constavam como concluídas.

As migrações locais `20261215141000` a `20261215150000` devem ser aplicadas em teste antes de verificar a versão atualizada. Mantenha o cron até validar os executores no servidor próprio e confirmar os resultados com dados descartáveis. O cron operacional ainda contém os lembretes e os alertas de orçamento.

- `RecurringTasks__RunInProcess=true` habilita a geração de recorrências a cada 15 minutos. O avanço das cadências e a gravação das datas legadas usam UTC. O fuso cadastrado na regra identifica o dia civil da tarefa.
- `BudgetAlerts__RunInProcess=true` habilita alertas de orçamento a cada 10 minutos. As verificações usam a chave existente por faixa de consumo, inclusive quando o cron SQL está ativo.
- Ambas as opções vêm desabilitadas e exigem a credencial de serviço no servidor. Valide inicialização sem requisição, segundo início sem duplicação, ocorrência já existente, alteração entre leitura e gravação, preferências e passagem para uma nova faixa de orçamento.
- Na grade, valide início e fim em Brasília, a limpeza de uma data e a rejeição de uma edição obsoleta. Em Meu trabalho, execute repasse, envio para teste, OK e devolução. Em Faturamento, confirme que duas tentativas vinculam cada apontamento uma vez e que cancelar rascunho libera o lote.

## Automações de tarefa em C#

Instale `20261216102000_task_automation_plans.sql` em teste antes de habilitar `TaskAutomations__UseCSharp=true`. A opção vem desligada e usa a chave de serviço somente para registrar os planos no banco. Faça o teste com uma sessão normal da aplicação e confira que a decisão em C# e os efeitos gravados correspondem à operação original. A gravação continua submetida à sessão, às verificações das RPCs e às políticas do banco.

Em uma operação com automações, o aplicativo faz uma primeira passagem com rollback e uma passagem de aplicação na mesma RPC. As ações em massa coletam as candidatas de todo o lote. A transação final confere novamente cada tarefa e regra. Em caso de conflito confirmado pelo banco, o aplicativo pode repetir a avaliação até três vezes. Uma falha de rede ou de autorização segue o tratamento normal da operação.

- `node Database/tests/automation_validation/validate.cjs` verifica as RPCs e os gatilhos em PostgreSQL descartável, incluindo rollback, escopo, mudança após a sondagem, notificações, lotes e espelhamento.
- Compile a solução em Release e execute `node Database/tests/automation_validation/http.cjs` para verificar as entradas autenticadas do Kanban, da grade, da edição no modal e das ações em massa. O teste usa um gateway HTTP local para o PostgreSQL descartável e uma sessão de teste. As instruções de PGlite no início deste guia também se aplicam.
- `node Database/tests/acceptance_validation/validate.cjs` cobre as transações de repasse, início e resultado de teste com as automações habilitadas no banco descartável. Na base de teste completa, repita os cenários autenticados antes de ativar no servidor.

A integração usa os cabeçalhos da requisição e o rollback transacional do [PostgREST](https://docs.postgrest.org/en/v16/references/transactions.html).

### Validação de 16/12/2026

No ambiente local, o PulseBoard compilado passou pelos fluxos autenticados de Kanban, edição pelo modal, ações em massa e grade, com antiforgery. A regressão em PostgreSQL descartável confirmou a deduplicação, a reavaliação após mudança de regra e o rollback integral do lote de 500 tarefas quando faltou uma decisão. Essa configuração usa PostgreSQL em memória e um gateway HTTP local.

Na organização Supabase consultada, o projeto PulseBoard estava ativo e sem branches de teste. A validação no Supabase hospedado aguarda a definição de um projeto separado. O cron operacional, o de recorrências e o de SLA estavam ativos na consulta de leitura.

Para testar o cadastro com classificação Projeto em um novo ambiente, aplique `20261216110000_create_task_project.sql` antes de executar esta versão. Confira criação, edição, remoção da classificação, preservação dos campos personalizados e SLA de Suporte. No Supabase PulseBoard a migração foi instalada como `20261217215939_create_task_project`.

Em 16/12/2026, a criação transacional com Projeto Suporte e a rejeição de valor inválido passaram em PostgreSQL descartável. A edição com Projeto Suporte e preservação dos outros campos personalizados passou no teste HTTP autenticado local. Em 17/12/2026, a RPC hospedada salvou a classificação Mensal com papel `authenticated` em um teste transacional revertido.

Em 18/12/2026, a criação com a classificação Mensal passou pela interface local autenticada em Projetos → Projeto Teste → Nova demanda. A tarefa permaneceu no quadro após recarregar e a classificação foi confirmada no Supabase PulseBoard. Na verificação para a implantação, a credencial de serviço configurada localmente recebeu HTTP 401 em `sla_worker_probe`. A migração das operações compartilhadas ficou pendente, e o cron SQL de SLA seguia ativo.

A credencial local foi substituída por uma chave dedicada do projeto PulseBoard no `appsettings.Local.json`. O `SupabaseClientFactory` carregou a configuração local e recebeu `true` de `sla_worker_probe`. A verificação de publicação confirmou que o arquivo de credenciais fica fora do pacote. A chave foi validada para o ambiente local.

Na transição das operações compartilhadas, pare a versão anterior, aplique `20261216123000_workspace_persistence.sql` e inicie a compilação correspondente. Faça essa sequência primeiro em uma base de teste e mantenha um ponto de restauração do banco e da aplicação para a janela de implantação. Até aplicar a migração, mantenha `WorkspaceOperations:Enabled` desligado (padrão). Nesse modo, a aplicação usa a sessão do usuário e as assinaturas anteriores. Após aplicar a migração no ambiente de destino e validar que a `Supabase:ServiceRoleKey` pertence ao mesmo projeto de `Supabase:Url`, inicie a aplicação com `WorkspaceOperations__Enabled=true`.
