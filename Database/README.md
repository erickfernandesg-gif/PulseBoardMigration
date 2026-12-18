# Banco de dados do PulseBoard

Em 18/12/2026, o Supabase PulseBoard recebeu as migrações abaixo. A validação
funcional autenticada ainda deve ser realizada.

Em 18/12/2026, passaram no Supabase os testes transacionais com rollback de
RLS, repasses encadeados, conclusão e rodada de testes. Um teste adicional
executou `persist_task_handoff_plan` e `persist_task_test_return_plan` com
perfis autenticados e confirmou o retorno após aprovação. As 16 funções dos
contratos instalados tiveram as permissões conferidas. Faturamento, lembretes,
recorrências, orçamento e automações ainda exigem testes funcionais próprios.

- `20261218013828_due_reminder_plans`
- `20261218013832_recurring_task_plans`
- `20261218013835_budget_alert_plans`
- `20261218013838_task_test_result_plan`
- `20261218013842_grid_date_plan`
- `20261218013845_invoice_status_plan`
- `20261218013848_invoice_draft_plan`
- `20261218013852_persist_task_handoff_and_test_plans`
- `20261218013907_task_automation_plans`

As migrações `sla_csharp_cutover` e `workspace_persistence` exigem transição
coordenada com o executor e a aplicação em uso. O cron de SLA segue ativo.

O projeto Supabase `cvusdlvkgltvwmqyadeg` já recebeu estas migrações. Os arquivos permanecem no repositório para auditoria e recuperação.

Em 24/09/2026, a política `boards_read` do projeto ativo recebeu um ajuste pontual:
o proprietário com perfil ativo é reconhecido diretamente na linha, antes das
regras existentes de leitura e participação em aprovações. Isso permite que
`INSERT ... RETURNING` devolva um projeto recém-criado sem afrouxar a política
de inserção. A mesma regra foi incorporada aos scripts
`boards_reliability_upgrade.sql` e `board_operations_integration_fix.sql` para
novas instalações. A verificação com papel `authenticated` e `ROLLBACK`
concluiu a inserção e confirmou que não restou projeto de teste.

A sequência histórica do esquema base e dos upgrades é:

1. `pulseboard_schema.sql`
2. `install_task_chat.sql`
3. `enterprise_upgrade.sql`
4. `security_hardening.sql`
5. `fix_tasks_rls_recursion.sql`
6. `boards_reliability_upgrade.sql`
7. `task_conversation_reliability_upgrade.sql` — completa conversa, imagens e menções e alinha as permissões à participação na demanda.
8. `notification_compatibility_fix.sql`
9. `respond_assignment_notification_fix.sql`
10. `task_assignment_trigger_fix.sql`
11. `board_operations_suite.sql` — colunas/WIP, ações em massa, auditoria por campo, aprovações, espelhos, dependências e SLA.
12. `remove_intake_forms.sql` — remove a estrutura legada de formulários públicos e seus dados.
13. `automation_project_scope_upgrade.sql` — pausa regras globais legadas e aplica automações apenas ao projeto configurado.
14. `board_operations_integration_fix.sql` — validação e integração de aprovações, substitutos, automações e ciclos de dependência.
15. `planning_workspace_upgrade.sql` — cockpit de planejamento, baseline transacional, dependências sem ciclos e recorrências idempotentes.
16. `planning_workspace_hardening.sql` — privilégios mínimos, políticas RLS sem sobreposição e índices dos relacionamentos de planejamento.
17. `planning_governance_scope_fix.sql` — limita alterações de baseline, vínculos, modelos e recorrências ao projeto ou equipe autorizada do gestor.
18. `billing_governance_upgrade.sql` — vincula contratos e faturas ao projeto, protege taxas históricas, controla aprovação, emissão e cancelamento de rascunhos.
19. `board_operation_profile_upgrade.sql` — classifica boards como entrega, suporte ou interno; preserva apontamentos e remove SLA apenas quando um board deixa de ser suporte.
20. `planning_audit_corrections.sql` — alinha a estimativa das novas baselines com o cálculo por tarefas-folha usado na Central de gestão.
21. `management_schedule_governance_fix.sql` — restringe a leitura e alteração de capacidade à pessoa, à sua equipe gestora ou ao administrador.
22. `board_details_reliability_fix.sql` — aplica concorrência no reagendamento do Gantt e exclusão definitiva segura de tarefas arquivadas.
23. `board_security_integrity_fix.sql` — restringe o histórico ao escopo autorizado, protege horas/faturamento contra exclusão em cascata e vincula aprovações e operações ao Board correto.
24. `board_activity_log_indexes.sql` — adiciona índices do feed de atividades usados pelas políticas de acesso e pela tela de detalhes.
25. `board_activity_log_write_hardening.sql` — bloqueia inserção direta de eventos de auditoria e deixa os fluxos legítimos registrados por rotinas com autorização explícita.

Para preparar uma instalação, confira também os scripts avulsos da área e os
deltas de `supabase/migrations/`. O [mapa de banco](../.codex/banco.md) relaciona
esses arquivos aos contratos usados pela aplicação e aponta dependências e
pendências de instalação.

Os scripts de upgrade são idempotentes sempre que possível. Alterações de produção devem ser aplicadas como migrações, nunca colando somente trechos isolados sem testar em uma transação.

## Verificações obrigatórias

- Em `/Boards`, um perfil ativo visualiza o resumo de todos os projetos após a instalação da migração de catálogo. O acesso ao detalhe continua limitado ao escopo autorizado no modo padrão.
- Executor recebe diretamente, conclui, devolve e transfere uma atribuição.
- Uma tarefa não conclui com vínculo pendente entre projetos ou checklist pendente.
- Arquivar preserva horas, comentários, arquivos e histórico.
- Edição com `row_version` antiga é recusada.
- A exclusão definitiva de tarefa ou Board com apontamentos é recusada; o registro deve permanecer arquivado.
- Toda atribuição gera registro em `task_assignments` e alerta para o destinatário.
- A função `generate_billing_invoice` existe e a emissão de fatura ocorre em uma única transação.
- Uma fatura em rascunho cancelada libera exatamente seus apontamentos; faturas emitidas ou pagas permanecem imutáveis e exigem estorno em processo separado.
- Quando houver recorrências ativas, confirme que o executor em uso está concluindo e preserva a chave única de cada ocorrência. Durante a validação no servidor próprio, mantenha o cron `pulseboard-recurring-tasks` ativo.

Para habilitar a grade geral, aplique supabase/migrations/20261210000100_activity_grid.sql após os upgrades existentes e antes de publicar a aplicação.

Aplique também 20261210000200_grid_planned_dates.sql para conservar a data civil da grade no fuso de São Paulo. No projeto PulseBoard, as duas migrações já estão instaladas.

Aplique supabase/migrations/20261211000100_task_testing.sql antes de publicar o fluxo de testes.

Após a migração de testes, aplique `supabase/migrations/20261211163505_remove_task_acceptance_and_approvals.sql` antes de publicar a aplicação. Valide em base de teste atribuições novas e antigas, revisão pendente e aprovação/devolução de teste; a migração não conclui atividades pendentes.

No projeto PulseBoard, a migração de remoção foi aplicada em 11/12/2026 e registrada remotamente como `20261211170356_remove_task_acceptance_and_approvals`. O teste `Database/tests/acceptance_live_rollback.sql` passou com rollback; a publicação da aplicação e a validação HTTP permanecem pendentes.

Para uma regressão local gratuita, consulte `Database/tests/acceptance_validation/validate.cjs` e as instruções de `.codex/operacao.md`. O teste usa funções e políticas selecionadas em PostgreSQL descartável, com esquema simplificado; não valida a integração HTTP nem substitui uma instalação completa do Supabase.

Após a migração de remoção dos aceites, aplique `supabase/migrations/20261211172239_return_completed_handoff.sql` para que a conclusão de etapas transferidas retorne a atividade aberta ao responsável anterior. Valide a cadeia de repasses e a aprovação e devolução de teste em conjunto.

Em seguida, aplique `supabase/migrations/20261211172717_harden_handoff_return_origin.sql` para impedir remetente forjado e exigir histórico anterior verificável. No projeto PulseBoard, as migrações foram aplicadas em 11/12/2026 sob as versões remotas `20261211172615_return_completed_handoff` e `20261211172744_harden_handoff_return_origin`. Os testes SQL transacionais de repasse e de rodada de testes passaram com rollback. A alteração dos textos e botões da interface ainda depende da publicação da aplicação local.

Por fim, `supabase/migrations/20261211181340_apply_task_completion_plan.sql` instala a operação transacional usada pela decisão C#. Foi aplicada ao PulseBoard em 11/12/2026 sob a versão remota `20261211181559_apply_task_completion_plan`. Publique a aplicação local para usar o plano C#; a função antiga continua disponível para o cliente já publicado. Valide `Database/tests/handoff_plan_live_rollback.sql` e a regressão da rodada de teste.

Aplique `supabase/migrations/20261211184231_return_test_result_to_sender.sql` para que OK e correções retornem a atividade aberta ao remetente. No PulseBoard foi aplicada em 11/12/2026 sob `20261211184443_return_test_result_to_sender`; o teste SQL transacional passou com rollback. A atualização dos textos da interface permanece pendente de publicação.

Aplique `supabase/migrations/20261215115236_retire_internal_task_prerequisites.sql` após as migrações de 11/12. No PulseBoard foi aplicada como `20261215115414_retire_internal_task_prerequisites`: vínculos internos são preservados em histórico privado e deixam de bloquear; vínculos entre projetos permanecem. A migração e as regressões de teste e transferência foram validadas com rollback antes da aplicação.

Pendente de instalação: `supabase/migrations/20261215122412_activity_support_sla.sql`. Aplique antes de publicar a aplicação que edita SLA nas grades; valide prazo em fuso de Brasília, alertas por tempo útil e nova notificação após reconfigurar o SLA, sem apagar notificações anteriores.

A migração local `supabase/migrations/20261215140000_due_reminder_plans.sql` instala as RPCs de leitura e gravação usadas pelos lembretes de vencimento em C#. Valide em uma base de teste e aplique antes de habilitar a geração em C# na central ou no processo em segundo plano. Consulte o [guia de operação](../.codex/operacao.md) para testar compatibilidade com a rotina SQL existente.

As migrações locais `20261215141000_recurring_task_plans.sql`, `20261215142000_budget_alert_plans.sql`, `20261215143000_task_test_result_plan.sql`, `20261215144000_grid_date_plan.sql`, `20261215145000_invoice_status_plan.sql` e `20261215150000_invoice_draft_plan.sql` acrescentam RPCs para decisões em C#. Instale-as em uma base de teste e valide a concorrência de cada plano antes de implantar a aplicação correspondente. A regressão em `Database/tests/acceptance_validation/validate.cjs` cobre as entradas antigas e os novos planos de repasse e de teste. Consulte o [guia de operação](../.codex/operacao.md) para as demais verificações.

A migração local `20261216102000_task_automation_plans.sql` acrescenta a preparação de planos de automação no esquema privado e a aplicação transacional. Mantenha a configuração desligada até aplicar e validar em ambiente de teste. Os comandos e os casos de regressão estão no [guia de operação](../.codex/operacao.md#automações-de-tarefa-em-c).

A migração `supabase/migrations/20261216110000_create_task_project.sql` adiciona a criação transacional com a classificação Projeto. No Supabase PulseBoard, foi registrada em 17/12/2026 como `20261217215939_create_task_project`. A criação com classificação Mensal foi validada sob o papel `authenticated` e revertida. Subtarefas e outras criações sem classificação usam `create_task_atomic` no modo padrão.

Para a autorização compartilhada em C#, valide `supabase/migrations/20261216123000_workspace_persistence.sql` em uma base de teste e implante a aplicação correspondente na mesma janela de mudança. A migração remove as assinaturas e políticas de exclusão substituídas, portanto a versão anterior da aplicação deve estar parada quando for aplicada. Use `Supabase:ServiceRoleKey` exclusivamente no servidor. Ative `WorkspaceOperations__Enabled=true` após validar a migração e a chave do ambiente de destino. Valide os bloqueios de horas e dependências e confira que `anon` e `authenticated` não têm execução nas novas assinaturas. Scripts históricos que chamam as assinaturas antigas referem-se ao esquema anterior.

A migração `supabase/migrations/20261217204340_boards_catalog_visibility.sql` foi aplicada ao PulseBoard em 17/12/2026 e registrada como `20261217204839_boards_catalog_visibility`. A validação no Supabase confirmou o retorno dos cinco projetos para um perfil comum ativo e preservou as políticas de `boards`. A lista em `/Boards` depende da publicação da aplicação correspondente.

A migração local `supabase/migrations/20261217214243_persist_task_handoff_and_test_plans.sql`
instala a gravação dos planos C# de repasse, devolução com dúvida e rodada de testes.
Ela depende do esquema de repasses e testes instalado pelas migrações de 11/12 e
pode coexistir com os endpoints anteriores. A versão atual usa os novos contratos
para esses fluxos. Valide as duas rotinas locais descritas no [guia de operação](../.codex/operacao.md)
antes de aplicar a migração ou publicar a versão correspondente.
