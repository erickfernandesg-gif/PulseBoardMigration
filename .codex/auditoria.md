# Auditoria técnica do PulseBoard

Verificação em 17/12/2026 sobre a branch `codex/pulseboard-alteracoes-locais`, com
base no commit `7d6aed2`. O `master` remoto apontava para `850c89d`. O Render é
usado somente para testes. O checkout, esse serviço de teste e o Supabase
hospedado têm versões diferentes.

## O que foi verificado

| Área | Evidência |
|---|---|
| Estrutura MVC | Os 19 controllers foram inventariados. A varredura de referências literais em Razor e JavaScript encontrou destino para 105 links e formulários, 28 referências de URL e 18 referências a parciais. O [catálogo](componentes.md) mostra os pontos de entrada por módulo. |
| Render de teste | `/health` e `/Auth/Login` responderam 200. `/`, `/Activities`, `/Boards`, `/Work` e `/Management` redirecionaram para o login sem sessão. `/Schedule/Calendar` respondeu 404 nessa versão de teste. A interação autenticada no Render ficou fora da verificação. [Ambiente de teste](https://pulseboard-zo9i.onrender.com/) |
| Aplicação local | Health check, login e recuperação de acesso responderam 200. As 15 rotas protegidas sondadas encaminharam para o login, incluindo `/Schedule/Calendar`. O teste HTTP com Supabase simulado passou em Kanban, ações em massa, edição do modal e grade com sessão e antiforgery. |
| Regressões | 80 testes .NET passaram e 1 teste HTTP dependente de Supabase real foi ignorado. Os testes de repasse, rodada de testes, RLS e automações passaram em PostgreSQL descartável. |
| Banco hospedado | As 32 tabelas públicas mapeadas pelo C# existem e têm RLS. Entre as 331 anotações de colunas e chaves, `time_logs.cost_amount` e `time_logs.billable_amount` são valores calculados em C#. `activity_log.audit_hash` é um mapeamento antigo, sem referência na aplicação além da declaração e sem coluna no ambiente consultado. A leitura do histórico usa as demais colunas. |
| Execução agendada | Os jobs SQL de heartbeat, alertas operacionais, recorrências e SLA estavam ativos e a última execução registrada de cada um terminou com sucesso. O job operacional ainda usa SQL para alertas de prazo e orçamento. A entrega efetiva de alertas e a execução do worker C# no Render ficaram fora da verificação. |
| Plataforma | A aplicação e o Dockerfile ainda usam .NET 7, cujo suporte terminou em 14/05/2024. A atualização do runtime deve ser validada como mudança separada da limpeza. [Política de suporte do .NET](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) |

A verificação estática cobre referências literais. Links construídos em tempo de execução,
fluxos dependentes de permissões e integrações externas exigem os testes indicados no
[guia de operação](operacao.md).

## Dependências ausentes no Supabase hospedado na data da auditoria

O cruzamento localizou 45 RPCs públicas chamadas pelo código neste recorte,
incluindo os nomes selecionados no cadastro de tarefas. **18 estavam ausentes**:
8 são chamadas nos fluxos padrão descritos e 10 pertencem a opções que precisam
ser habilitadas. Funções antigas verificadas à parte não entram nessa contagem.

| Fluxo | Funções ausentes | Migração no checkout |
|---|---|---|
| Editar início ou fim na grade de atividades e na tabela do quadro | `apply_grid_date_plan` | [Plano de datas](../supabase/migrations/20261215144000_grid_date_plan.sql) |
| Repassar, iniciar teste ou registrar seu resultado | `apply_task_handoff_plan`, `apply_task_test_start_plan`, `apply_task_test_result_plan` | [Planos de repasse e teste](../supabase/migrations/20261215143000_task_test_result_plan.sql) |
| Criar uma demanda com classificação Projeto no modo padrão | `create_task_with_project` | [Criação com classificação](../supabase/migrations/20261216110000_create_task_project.sql) |
| Gerar rascunho e atualizar situação da fatura | `read_invoice_draft_logs`, `apply_invoice_draft_plan`, `apply_invoice_status_plan` | [Rascunho](../supabase/migrations/20261215150000_invoice_draft_plan.sql) e [situação](../supabase/migrations/20261215145000_invoice_status_plan.sql) |
| Executar lembretes, recorrências ou alertas de orçamento em C# | `read_due_reminder_candidates`, `apply_due_reminder_plans`, `read_recurring_task_candidates`, `apply_recurring_task_plan`, `read_budget_alert_candidates`, `apply_budget_alert_plans` | [Lembretes](../supabase/migrations/20261215140000_due_reminder_plans.sql), [recorrências](../supabase/migrations/20261215141000_recurring_task_plans.sql) e [orçamento](../supabase/migrations/20261215142000_budget_alert_plans.sql) |
| Habilitar automações de tarefa em C# | `stage_task_automation` | [Planos de automação](../supabase/migrations/20261216102000_task_automation_plans.sql) |
| Habilitar operações compartilhadas | `persist_workspace_grid_task`, `persist_workspace_task`, `persist_workspace_board_deletion`. As funções remotas de movimentação, arquivo, restauração e exclusão de tarefas ainda têm as assinaturas anteriores. | [Operações compartilhadas](../supabase/migrations/20261216123000_workspace_persistence.sql) |

Os quatro primeiros fluxos chamam os novos contratos nas ações descritas sem
depender das opções de ativação dos últimos três grupos. Para integrar o pacote
ao `master`, registre as diferenças das duas linhas de desenvolvimento e valide
as migrações necessárias em um banco de teste antes do deploy. Use contas de
usuário comum, gestor e administrador para conferir as telas, as gravações e o
escopo de acesso. Para operações compartilhadas, siga a janela descrita em
[Operação e validação](operacao.md), pois essa migração substitui assinaturas
usadas pelo aplicativo anterior.

Após a auditoria, `create_task_with_project` foi instalada no Supabase PulseBoard
como `20261217215939_create_task_project`. A gravação com classificação Mensal
foi confirmada sob o papel `authenticated`, com a tarefa de validação revertida.

## Onde cada regra roda hoje

| Regra | Parte em C# | Papel do SQL hospedado ou da migração local |
|---|---|---|
| Prazo de SLA | `SlaDeadlineService` consulta feriados e `SlaRules` calcula o vencimento em horário útil. | `apply_sla_deadline_plan` e `update_task_with_sla_plan` existem. O gatilho `set_task_sla` exige o prazo calculado pela aplicação quando o SLA muda e controla a revisão. |
| Alerta de SLA | `SlaAlertProcessor` decide nível, destinatário e chave de deduplicação. O executor C# já tem contrato no banco. | `apply_sla_alert_plan` e `sla_worker_probe` existem para `service_role`. O cron SQL chama `private.generate_sla_alerts` e continua ativo. A existência do contrato não comprova que o executor C# assumiu o agendamento. |
| Conclusão de etapa recebida | `TaskCompletionRules` escolhe finalizar ou devolver e identifica a etapa anterior. | `apply_task_completion_plan` existe. Confere a versão e a cadeia, e grava tarefa, atribuições e histórico em uma transação. |
| Repasse e rodada de testes | O serviço valida entrada, e `TaskTestingRules` valida o início e calcula o resultado da rodada. | As novas RPCs da tabela de pendências ainda faltam. Na migração local, os planos de repasse e início travam a versão e chamam `handoff_task` e `start_task_test`. O plano de resultado ainda localiza a etapa anterior e grava o retorno no SQL. As funções legadas `handoff_task`, `start_task_test` e `finish_task_test` continuam presentes no banco hospedado. |
| Datas e classificação da grade | `ActivityDateRules` interpreta a data civil de Brasília, e `ActivityGrid` contém as opções de classificação. | `apply_grid_date_plan` faria a gravação com permissão e versão. `create_task_with_project` ainda confere a classificação e grava tarefa e campo personalizado juntos. Ambas faltam. `edit_grid_activity` e `create_task_atomic` existem. |
| Faturamento | `InvoiceDraftRules` calcula os valores e `BillingRules` avalia as transições. | Os contratos novos ainda faltam. O SQL do rascunho também confere contrato, elegibilidade, valores e concorrência, e vincula horas, fatura e itens em uma transação. O plano de situação delega os efeitos a `update_billing_invoice_status`. As RPCs legadas de geração e situação existem. |
| Alertas de prazo e orçamento, recorrência | `DueReminderRules`, `BudgetAlertRules` e `RecurringTaskPlanner` calculam os planos. | As RPCs de leitura e gravação ainda faltam. Os crons SQL de alertas operacionais e recorrências continuam ativos. O plano de recorrência ainda usa `xmin` para concorrência. |
| Automação de tarefa | `TaskAutomationRules` calcula os efeitos quando a opção C# é habilitada. | `stage_task_automation` está ausente. A migração local mantém o gatilho para capturar o estado e aplicar o plano dentro da transação. No ambiente hospedado, o gatilho `execute_task_automations` ainda está ativo. |
| Operações compartilhadas | `WorkspaceAccessRules` verifica o perfil ativo e a identidade em C# quando o modo compartilhado é habilitado. | A migração local ainda contém regras de ordenação, dependência, arquivo e exclusão. Ela cria contratos por ator, remove quatro assinaturas usadas no modo padrão e retira as políticas de exclusão direta. Aplicá-la com o modo compartilhado desligado deixa movimentação, arquivo, restauração e exclusão chamando contratos removidos. |
| Aceite e aprovação de entrega retirados | A interface de aceite e os modelos de aprovação deixaram de ser usados. Autorizar horas no faturamento e aprovar uma rodada de testes continuam fluxos distintos. | `review_task`, `add_task_approval_step` e `decide_task_approval` permanecem no catálogo, sem execução para `authenticated`. O gatilho legado de início de aprovação chama `private.activate_task_approval`, que hoje só retorna. A ausência de uso dessas rotinas corresponde à retirada do fluxo, e não às pendências dos fluxos ativos. |

Ainda existem gatilhos ativos de limite de trabalho em andamento (WIP),
espelhamento, notificação de atribuição, versionamento, auditoria, bloqueio de
exclusão com apontamentos, proteção de taxas e prevenção de ciclos. São regras
ou garantias de integridade que precisam de um caminho correspondente antes
de o código deixar de depender deles.

## Preparação para o Oracle

Na atualização local posterior à auditoria, `Activities/Save` deixou de chamar
`apply_grid_date_plan`. O C# interpreta a data civil e o adaptador atualiza
`tasks` pela sessão autenticada em uma única operação condicional. A RPC de datas
continua ausente no Supabase hospedado, mas deixou de ser necessária nessa versão.

Na etapa seguinte, o C# passou a montar os planos de repasse, devolução com dúvida
e retorno de teste. A versão local chama `persist_task_handoff_plan` e
`persist_task_test_return_plan`, definidos em
[`20261217214243_persist_task_handoff_and_test_plans.sql`](../supabase/migrations/20261217214243_persist_task_handoff_and_test_plans.sql).
Esses contratos substituem as chamadas aos planos intermediários que aparecem
na tabela histórica acima. A nova migração permanece local.

O objetivo é manter as decisões no C# e limitar o banco a dados, restrições
de integridade e transações. Uma RPC temporária pode preservar a gravação
atômica durante essa transição. Alterações de tarefa, atribuição e histórico,
ou de fatura, itens e horas, devem continuar em uma transação. Cada chamada
independente ao PostgREST tem sua própria transação. [Transações no PostgREST](https://docs.postgrest.org/en/stable/references/transactions.html)

1. Usar a edição de datas como primeiro fluxo de referência. O cálculo já
   está isolado. O contrato de persistência precisa receber a data calculada,
   conferir escopo e versão e devolver a versão gravada.
2. Repetir por fluxo, mantendo regras e testes C# independentes de PostgREST.
   Concentrar leitura e gravação específicas do banco em adaptadores, com os
   contratos transacionais definidos para cada caso de uso.
3. Validar jobs em teste, com comparação de resultados, idempotência e nova
   execução após falhas. Fazer a troca de executor somente depois de comprovar
   que a gravação C# funciona. Tratar faturamento com regressões de concorrência,
   vínculo de horas, arredondamento e estorno.
4. Mapear antes da troca do banco os contratos que ainda usam `auth.uid()`,
   RLS, JSONB, `xmin` e gatilhos PostgreSQL. Preservar autorização e integridade
   ao substituir cada mecanismo. Supabase Auth e Storage são dependências
   separadas do banco para login, recuperação de senha e arquivos privados.

A investigação original usou o catálogo e o histórico de jobs em modo somente leitura.
O ajuste posterior da edição de datas foi feito na aplicação local, com teste em
banco descartável. O esquema hospedado, os jobs e o ambiente Render ficaram fora
da implantação.

## Limpeza do checkout

- A central usa `NotificationsController` e `WorkManagementService`. A leitura de
  auditoria como notificação e a marcação antiga em `profiles` foram retiradas do código C#.
- Modelos de aprovação de entrega e campos de formulário de aceite sem consumidores
  foram retirados da aplicação. Os critérios de etapa, a rodada de testes e o SQL
  histórico continuam documentados em [Fluxos](fluxos.md) e [Banco](banco.md).
- A listagem duplicada de tarefas e a substituição avulsa de colaboradores foram
  retiradas de `BoardService`. Os dados do quadro vêm do fluxo de detalhes, e a
  edição de colaboradores segue a mesma transação que atualiza a tarefa.
- A rota `/Home/Privacy` servia uma página em inglês do template inicial, sem texto
  de privacidade e sem link na aplicação. O placeholder e sua action foram retirados.
- O [README](../README.md) agora apresenta um mapa de pastas, os comandos de execução
  e a referência aos fluxos vigentes. Scripts históricos de banco ficam no
  [inventário de migrações](../Database/README.md).
