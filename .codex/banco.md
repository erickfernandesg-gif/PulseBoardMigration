# Banco de dados e integrações

## Onde conferir o esquema

- `project_milestones` é uma tabela legada do esquema base. Os registros existentes são preservados e o Cronograma não consulta essa tabela.
- [Database/README.md](../Database/README.md) descreve a sequência do esquema base e dos upgrades históricos. `Database/pulseboard_schema.sql` estabelece o núcleo. Há scripts pontuais adicionais para compatibilidade, governança administrativa, faturamento e preferências, além de scripts de dados de teste.
- `supabase/migrations/` contém os deltas versionados do piloto em ordem temporal. Vários alteram uma definição existente e checam sua versão esperada. Compare com o nível do ambiente antes de aplicar.
- Para localizar a definição efetiva, busque o nome da tabela, função, política ou trigger nos dois diretórios. Considere a ordem dos scripts e procure substituições por `CREATE OR REPLACE` e por `pg_get_functiondef`. A configuração de um projeto conectado pode ter diferenças em relação ao checkout.
- A [auditoria de regras e persistência](auditoria.md#onde-cada-regra-roda-hoje) cruza o código C# com as funções, os gatilhos e os agendamentos do Supabase hospedado.
- A sequência histórica não lista todos os scripts avulsos usados pela aplicação. Ao preparar uma base nova, valide os contratos da área na base de teste. O arquivo avulso `protect_billed_contract_deletion.sql` tem uma expressão `USING` iniciada por `and` e precisa de revisão antes de uso.

## Domínios, RPCs e SQL

| Domínio | Contratos principais | Onde investigar |
|---|---|---|
| Identidade e organização | `profiles`, `teams`, `clients`, `user_rates`, `update_own_profile_name` | Esquema base, `enterprise_upgrade.sql`, `security_hardening.sql`, `admin_permissions_hardening.sql` e migração de segurança do piloto. |
| Projetos e tarefas | `boards`, `tasks`, `task_collaborators`, `task_checklists`, `activity_log`, `create_task_atomic`, `update_task_atomic`, `move_task_atomic`, `update_task_schedule_atomic`, `archive_task`, `restore_task`, `permanently_delete_archived_task` | `fix_tasks_rls_recursion.sql`, família `boards_reliability_upgrade.sql` / `board_details_reliability_fix.sql` / `board_security_integrity_fix.sql` e scripts `board_activity_log_*`. |
| Handoff e notificações | `task_assignments`, `task_followers`, `task_dependencies`, `notifications`, `notification_preferences`, `handoff_task`, `respond_task_assignment`, `return_task_with_question`, `review_task`, `ensure_due_notifications` | Esquema base, `install_task_chat.sql`, scripts de schema/compatibilidade de notificações, `respond_assignment_notification_fix.sql`, `task_assignment_trigger_fix.sql`, `settings_notification_preferences.sql` e migrações do piloto. |
| Conversa, arquivos e busca | `task_comments`, `task_comment_attachments`, `task_mentions`, `task_files`, `search_workspace` | `install_task_chat.sql`, `enterprise_upgrade.sql`, `task_conversation_reliability_upgrade.sql` e migração de segurança do piloto. |
| Operações do quadro | `task_field_history`, `task_approval_steps`, `approval_delegations`, `task_field_mirrors`, `automations`, `bulk_manage_tasks`, `add_task_approval_step`, `delete_task_approval_step`, `decide_task_approval` | `board_operations_suite.sql`, `board_operations_integration_fix.sql`, `automation_project_scope_upgrade.sql`, `board_operation_profile_upgrade.sql`, `remove_intake_forms.sql` e migrações de automação, aprovação e SLA. |
| Planejamento, capacidade e cronograma | `work_schedules`, `company_holidays`, `user_absences`, `project_baselines`, `portfolio_dependencies`, `task_templates`, `recurring_task_rules`, `capture_project_baseline`, `add_portfolio_dependency` | Esquema base, família `planning_*.sql`, `management_schedule_governance_fix.sql` e migrações de segurança e recorrência do piloto. |
| Faturamento | `time_logs`, `client_contracts`, `billing_invoices`, `billing_invoice_items`, `review_billing_time_log`, `generate_billing_invoice`, `update_billing_invoice_status`, `delete_pending_billing_time_log`, `reopen_billing_time_log`, `reverse_invoice_and_delete_time_log`, `delete_cancelled_billing_invoice`, `clean_demo_billing_scenario` | `billing_governance_upgrade.sql`, `protect_billed_contract_deletion.sql`, scripts `fix_billing_review_*.sql`, `delete_pending_billing_time_log.sql`, `reopen_approved_billing_time_log.sql`, `reverse_invoice_and_delete_time_log.sql`, `test_billing_cleanup.sql` e migração de permissões financeiras do piloto. |

## Migrações versionadas do piloto

| Arquivo em `supabase/migrations/` | Mudança |
|---|---|
| `20261118123801_pilot_security_and_reliability.sql` | Escopo de comentários, seguidores, papéis, equipe, aprovação e delegação. Geração de alertas e agendamento de alertas/recorrências via `pg_cron`. |
| `20261118124446_pilot_approval_trigger_reliability.sql` | Ativação da etapa de aprovação exigida e exposição controlada da função de ativação. |
| `20261118124609_retire_global_automations.sql` | Desativa regras globais e exige quadro nas regras ativas. |
| `20261118125005_approval_workflow_state_alignment.sql` | Usa `in_progress` para o workflow da tarefa onde a decisão SQL gravava `accepted`. |
| `20261118125053_billing_rpc_execution_permissions.sql` | Ajusta permissões de execução das implementações de geração e atualização da fatura. |
| `20261118125536_handoff_and_recurring_assignments.sql` | Ajusta estados explícitos da atribuição e usa a autoria da recorrência para disparar atribuição. |
| `20261118130342_sla_business_clock_progress.sql` | Usa intervalos precisos no relógio útil para evitar que o cálculo trave no último minuto. |

## RLS, armazenamento e jobs

- A migração `20261217204340_boards_catalog_visibility.sql` adiciona `list_board_summaries()` para a lista de projetos. A função exige perfil ativo e retorna ID, nome, descrição, situação, saúde e perfil de operação de todos os projetos, ordenados do mais recente ao mais antigo. A execução é concedida a `authenticated`. As políticas de acesso às tabelas continuam aplicadas às consultas de detalhes e às operações de alteração.
- Trate os atributos PostgREST e os nomes/assinaturas das RPCs como contratos entre C# e SQL. Alterações de autorização devem considerar identidade, projeto, equipe, participação na tarefa e privilégios das funções.
- Use o cliente da sessão para consultas e metadados. `ServiceRoleKey` é reservada às operações privilegiadas do servidor, como administração de identidade e acesso aos objetos privados após verificar a autorização aplicável. Mantenha a chave fora do Git e do navegador.
- Os buckets privados são `task-chat` (imagens da conversa) e `task-files` (arquivos da tarefa). `BoardService` resolve o bucket pelo caminho armazenado ao baixar e remover arquivos. Arquivamento preserva os objetos. A exclusão definitiva remove objetos após a exclusão no banco, com tratamento de falha de Storage.
- `pulseboard-operational-alerts` foi configurado para rodar a cada 10 minutos e `pulseboard-recurring-tasks` a cada 15 minutos. Confira sua execução no ambiente ao investigar alertas agendados ou recorrências. As rotinas atuais continuam no banco durante a validação dos executores em C#.

A migração local `20261215140000_due_reminder_plans.sql` acrescenta `read_due_reminder_candidates` e `apply_due_reminder_plans`, ambas restritas a `service_role`. A leitura retorna candidatas paginadas por tarefa, com prazo em `timestamptz`, dados dos destinatários e preferências. Na aplicação de cada lote, a RPC bloqueia as tarefas para leitura, verifica prazo exato, versão, escopo do destinatário, estado e preferências, e insere as notificações na mesma transação. O índice de `notifications.deduplication_key` resolve conflitos com outros executores e com o cron operacional, que usa as mesmas chaves `due:` e `overdue:`. A migração preserva `ensure_due_notifications` para clientes anteriores e o cron operacional que também gera alertas de orçamento.

Para validar mudanças de comportamento SQL em um ambiente de teste, use as verificações em [operação](operacao.md).

A migração 20261210000100_activity_grid.sql cria as RPCs create_grid_activity e edit_grid_activity com RLS da sessão. O cadastro usa um quadro de rotina por proprietário ou um quadro escolhido. Equipe e classificação ficam em tasks.custom_fields (activity_team e activity_project). A edição bloqueia a linha, compara row_version e delega movimentações a move_task_atomic.

A migração grid_planned_dates grava início e fim editados na grade à meia-noite de America/Sao_Paulo. Ambas as migrações da grade foram aplicadas no projeto PulseBoard em 10/12/2026.

Na versão local atual, `Activities/Save` converte início e fim em C# e atualiza diretamente uma das colunas `start_date` ou `due_date` de `tasks`. O filtro da atualização inclui o ID, a versão recebida e `archived_at is null`. A política `tasks_update` aplica `private.can_edit_task` e os gatilhos existentes validam o intervalo, auditam alterações e incrementam `row_version`. A RPC `apply_grid_date_plan` permanece no histórico como contrato intermediário e deixou de ser dependência dessa versão.

A migração 20261211000100_task_testing.sql usa tasks.custom_fields.testing para vincular a rodada ativa e a coluna de origem. As RPCs start_task_test e finish_task_test reutilizam o handoff e a resposta à atribuição em uma transação. Gatilhos protegem etapa, executor e atribuição da rodada contra alterações por outros caminhos.

A migração `20261211163505_remove_task_acceptance_and_approvals.sql` desativa aceite e validação de entrega, inclusive a exigência legada em `validate_task_integrity`, preservando bloqueios de checklist e dependências; mantém o estado interno `accepted` por compatibilidade, sem decisão do usuário. Pendências passam a ativas, revisões abertas retornam ao executor quando identificado e etapas de aprovação abertas são canceladas preservando o histórico. Testes mantêm aprovação e devolução transacionais. Aplicada ao projeto PulseBoard em 11/12/2026 com versão remota `20261211170356`; a versão correspondente da aplicação ainda precisa ser publicada.

A migração `20261211172239_return_completed_handoff.sql` liga atribuições transferidas à atribuição anterior e altera `respond_task_assignment` para devolver etapas ao remetente, sem concluir a tarefa nem mudar sua coluna. A migração `20261211172717_harden_handoff_return_origin.sql` impede forjar o remetente e exige uma atribuição anterior verificável; para registros antigos, procura a atribuição concluída mais recente do remetente. Se não encontrar, informa o usuário para transferir ao responsável adequado. A transação protege a troca de atribuição, responsável, histórico e alerta. Aplicadas ao projeto PulseBoard em 11/12/2026 como `20261211172615_return_completed_handoff` e `20261211172744_harden_handoff_return_origin`.

`20261211181340_apply_task_completion_plan.sql` cria `apply_task_completion_plan`: recebe a decisão produzida por `TaskCompletionRules` e valida autorização, versão, estado e coerência do destino e da cadeia sob bloqueio antes de gravar. A rotina antiga `respond_task_assignment` é preservada para clientes anteriores enquanto a aplicação nova não for publicada; portanto a decisão legada ainda existe no banco durante a transição. Aplicada no PulseBoard em 11/12/2026 como `20261211181559_apply_task_completion_plan`.

`20261217214243_persist_task_handoff_and_test_plans.sql` é a migração local do repasse,
da devolução com dúvida e da rodada de testes. `persist_task_handoff_plan` e
`persist_task_test_return_plan` recebem os planos C#, verificam sessão,
versão e coerência da cadeia sob bloqueio, e gravam as alterações juntas.
A aplicação usa a sessão autenticada e o mesmo fluxo de automações de tarefas.
As funções antigas ficam disponíveis para clientes anteriores.

`20261211184231_return_test_result_to_sender.sql` altera `finish_task_test` para registrar OK ou correções e devolver a atividade aberta ao remetente, na coluna de origem, com histórico e cadeia preservados. A alteração do marcador, da atribuição, da tarefa e do resultado é transacional. Aplicada no PulseBoard em 11/12/2026 como `20261211184443_return_test_result_to_sender`.

A migração `20261215115236_retire_internal_task_prerequisites.sql` foi aplicada no PulseBoard como versão remota `20261215115414`. Ela move os vínculos entre atividades do mesmo projeto para `private.retired_internal_task_dependencies`, com RLS e acesso revogado, e impede recriação por clientes antigos; não altera vínculos entre projetos. A operação usa bloqueio e transação para copiar e desativar os registros de forma consistente.

Pendente: `20261215122412_activity_support_sla.sql` adiciona revisão protegida aos SLAs, permite editá-los na RPC da grade, preserva SLAs ao trocar o perfil do quadro e substitui a rotina agendada de alertas por limiares em tempo útil e deduplicação por revisão. O banco deve coordenar cálculo do prazo, revisão e inserção de alertas atomicamente entre requisições e o job concorrente. Não altera prazos já cadastrados. Validação com rollback não significa instalação.

`20261215123841_sla_apply_alert_plan.sql` instala a RPC transacional restrita a `service_role`, presente no Supabase PulseBoard. Ela confere versão, prazo exato e revisão e insere o alerta com deduplicação. O prazo é um `timestamptz`, incluindo microssegundos. O C# decide o destinatário e o nível do alerta.

`20261215124431_sla_deadline_plan.sql` troca o cálculo do gatilho por gravação de prazo calculado em C#, com edição de tarefa e colaboradores em uma transação e `row_version`. O Supabase PulseBoard registra essa migração como `20261215125200_sla_deadline_plan`.

### Planos locais de recorrência, orçamento e operações

| Migração local | Contrato |
|---|---|
| `20261215141000_recurring_task_plans.sql` | Leitura e gravação por `service_role`. Bloqueia regra e quadro, verifica as versões lidas e cria a ocorrência e avança a regra na mesma transação. A chave única continua sendo regra e instante da ocorrência. Uma colisão avança o calendário sem aumentar a contagem. |
| `20261215142000_budget_alert_plans.sql` | Leitura e gravação por `service_role`. A soma usa o custo histórico dos apontamentos. A gravação verifica destinatário, preferência, orçamento, configuração e soma antes de inserir. A chave `budget:<quadro>:<faixa>` é compatível com o cron SQL. |
| `20261215143000_task_test_result_plan.sql` | A sessão autenticada envia planos de repasse e teste com `row_version`. As RPCs conferem autorização, executor, rodada e cadeia e gravam em uma transação. |
| `20261215144000_grid_date_plan.sql` | A sessão edita início ou fim já calculado pelo aplicativo. A RPC aplica RLS, acesso da tarefa e `row_version` sob bloqueio. |
| `20261215145000_invoice_status_plan.sql` | Confere autorização e situação esperada sob bloqueio e executa a transição oficial, incluindo liberação dos apontamentos no cancelamento de rascunho. |
| `20261215150000_invoice_draft_plan.sql` | Expõe à sessão autorizada as horas elegíveis. A gravação bloqueia o conjunto de horas, confere elegibilidade, valores e contrato, cria fatura e itens e vincula exatamente as horas verificadas. Usa a mesma trava por projeto, cliente e período do fluxo anterior. |

`20261216102000_task_automation_plans.sql` mantém o gatilho síncrono como ponto de gravação. A sondagem observa as alterações candidatas e usa um gatilho diferido para devolver os dados ao servidor com rollback. A execução final aplica o plano C# depois de conferir a versão da tarefa e os dados usados na decisão. As observações são associadas à tarefa e à versão, inclusive em lotes. Uma operação incompleta ou com dados diferentes é revertida por inteiro. Gatilhos internos preservam o comportamento de espelhamento e deduplicação de alertas.

`stage_task_automation` é restrita a `service_role`. O plano temporário fica em esquema privado, vinculado à identidade da sessão e à RPC, expira em dois minutos e é consumido na transação final. A chamada de gravação usa o token da sessão original, com as mesmas políticas RLS. Chamadas de clientes anteriores usam a execução SQL. O banco ainda captura a linha de base, impede ciclos no portfólio, registra as taxas históricas de horas e executa os estornos financeiros.

A criação sem classificação Projeto, incluindo subtarefas, usa `create_task_atomic` com a sessão autenticada. A migração local 20261216110000_create_task_project.sql instala `create_task_with_project` para criar a tarefa e gravar a classificação na mesma transação quando informada. A edição continua usando update_task_with_sla_plan e row_version.

Implemente novas decisões de negócio em C#. Ao substituir uma regra que já exista no banco, identifique os consumidores e retire a implementação antiga na transição validada. Preserve as garantias de integridade e as operações transacionais durante a troca.

A migração `20261216123000_workspace_persistence.sql` retira as assinaturas antigas de movimentação, arquivamento, restauração e exclusão de tarefas, e as políticas de exclusão direta. As assinaturas substitutas são de uso exclusivo do servidor e recebem o ator validado pelo C# para os registros de auditoria. As políticas de leitura por sessão continuam válidas fora das leituras compartilhadas de projetos e tarefas feitas pelo backend. As rotinas mantêm a persistência transacional, a verificação de versão, as dependências e a proteção de apontamentos.
