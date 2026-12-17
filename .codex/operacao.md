# Operação e validação

## Desenvolvimento

- O projeto web e os testes têm alvo `net7.0`. O Dockerfile usa SDK e runtime 7.0. Use um SDK compatível e runtime ASP.NET Core 7 para execução local. O SDK pode sinalizar que o alvo saiu de suporte.
- O [README](../README.md) apresenta os nomes de configuração do Supabase. Use User Secrets ou variáveis `Supabase__Url`, `Supabase__AnonKey` e `Supabase__ServiceRoleKey`. Configure o Supabase de teste com os contratos documentados em [banco de dados](banco.md).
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
| Regressão de banco | `Database/tests/pilot_regression.sql` exige base de teste migrada, um admin ativo e dois usuários comuns ativos. Exercita operações sob papel autenticado e termina em `ROLLBACK`. |
| Interface | Use a tela e o papel reais do fluxo alterado. Em ações AJAX, verifique payload, antiforgery, resposta e estado exibido. Em permissões, verifique um acesso permitido e um acesso negado por escopo. |

## Render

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

Para o fluxo de testes, valide repasse, teste OK e devolução com correções, RLS e antiforgery. `Database/tests/acceptance_live_rollback.sql` e `Database/tests/handoff_plan_live_rollback.sql` executam verificações transacionais com rollback; o teste HTTP exige chave administrativa válida.

A remoção dos pré-requisitos internos foi validada em transação com rollback antes da migração `20261215115414` no PulseBoard; o histórico fica privado e os vínculos entre projetos permanecem. Após atualizar a aplicação, teste também a tela de detalhes e as ações de teste com sessão autenticada.

SLA: o workflow GitHub Actions chama POST /internal/jobs/sla a cada 15 minutos usando SLA_JOB_TOKEN, igual à variável SlaJob__Token no Render; a chave de serviço fica apenas no servidor. O agendamento pode atrasar ou ser desativado por inatividade do repositório. Confira histórico de execuções e alerte em caso de falhas.
