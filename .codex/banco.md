# Banco de dados e integrações

## Onde conferir o esquema

- `project_milestones` é uma tabela legada do esquema base. Os registros existentes são preservados e o Cronograma não consulta essa tabela.
- [Database/README.md](../Database/README.md) descreve a sequência do esquema base e dos upgrades históricos. `Database/pulseboard_schema.sql` estabelece o núcleo. Há scripts pontuais adicionais para compatibilidade, governança administrativa, faturamento e preferências, além de scripts de dados de teste.
- `supabase/migrations/` contém os deltas versionados do piloto em ordem temporal. Vários alteram uma definição existente e checam sua versão esperada. Compare com o nível do ambiente antes de aplicar.
- Para localizar a definição efetiva, busque o nome da tabela, função, política ou trigger nos dois diretórios. Considere a ordem dos scripts e procure substituições por `CREATE OR REPLACE` e por `pg_get_functiondef`. A configuração de um projeto conectado pode ter diferenças em relação ao checkout.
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
- `pulseboard-operational-alerts` foi configurado para rodar a cada 10 minutos e `pulseboard-recurring-tasks` a cada 15 minutos. Confira sua execução no ambiente ao investigar alertas agendados ou recorrências. A geração recorrente pertence ao banco.

Para validar mudanças de comportamento SQL em um ambiente de teste, use as verificações em [operação](operacao.md).

As migrações de 11/12/2026 removem aceite e aprovação de entrega e criam o fluxo transacional de teste e retorno de etapas. `apply_task_completion_plan` valida autorização, versão e plano decidido em C#. `finish_task_test` devolve ao remetente o resultado OK ou as correções sem concluir a atividade. As migrações correspondentes foram aplicadas no Supabase PulseBoard.

A migração `20261215115236_retire_internal_task_prerequisites.sql` foi aplicada no PulseBoard como versão remota `20261215115414`. Ela move os vínculos entre atividades do mesmo projeto para `private.retired_internal_task_dependencies`, com RLS e acesso revogado, e impede recriação por clientes antigos; não altera vínculos entre projetos. A operação usa bloqueio e transação para copiar e desativar os registros de forma consistente.

As migrações activity_support_sla, sla_apply_alert_plan e sla_deadline_plan preparam revisão, persistência atômica e versão do SLA. O prazo e o nível de alerta são calculados em C#. As RPCs restringem acesso e conferem concorrência; a troca do cron exige validação operacional.
