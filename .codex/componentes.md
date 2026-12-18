# Catálogo de componentes

## Controllers

A rota convencional é `/{controller}/{action}/{id?}`. `Dashboard/Index` é o destino padrão e encaminha os perfis autenticados a `Activities/Index`. Os formulários de escrita usam POST com antiforgery global. Formulários podem redirecionar com `TempData` e ações usadas por JavaScript podem devolver JSON.

| Controller em `Controllers/` | Acesso | Ações e responsabilidade | Serviço e tela |
|---|---|---|---|
| `ActivitiesController.cs` | Sessão | `Index` monta a grade por competência. `Save` cria atividades e edita células, incluindo início, fim e SLA. | `ActivityGrid`, `BoardService`, `Views/Activities/` e `wwwroot/js/activity-grid.js` |
| `AdminController.cs` | `AdminOnly` | `Index` abre organização. `SaveTeam`/`DeleteTeam`, `SaveClient`/`DeleteClient` gerem equipes e clientes. `CreateUser`, `UpdateUser`, `DeleteUser`, `ReactivateUser` cadastram, editam, desativam e reativam pessoas. | `WorkspaceService`, `Views/Admin/` |
| `AuthController.cs` | Anônimo | `Login` valida credenciais e cria cookie, `Logout` encerra a sessão, `ForgotPassword` dispara recuperação, `ResetPassword` usa o token de recuperação e `AccessDenied` exibe acesso negado. | `AuthService`, `Views/Auth/` |
| `AutomationsController.cs` | Sessão e gestão do quadro indicado | `Index` abre editor por `boardId`, `Save`, `Toggle`, `Delete` gerem regras daquele projeto. | `WorkspaceService` + `BoardOperationsService`, `Views/Automations/` |
| `BillingController.cs` | `FinanceAccess` | `Index` abre o período. `SaveContract`/`DeleteContract` gerem contratos. `ReviewLog`, `DeletePendingLog`, `ReopenLog` e `ReverseInvoiceAndDeleteLog` tratam horas. `GenerateInvoice`, `UpdateInvoice` e `DeleteCancelledInvoice` tratam faturas. `CleanDemoScenario` usa a rotina SQL específica de limpeza de demonstração. | `BillingService`, `Views/Billing/` |
| `BoardOperationsController.cs` | Sessão, com escopo de gestão por operação | `Index`, `SaveColumns`, `Bulk` operam colunas e tarefas em massa. `AddMirror`/`DeleteMirror`, `AddCrossDependency`/`DeleteCrossDependency` mantêm espelhos e vínculos externos. `Import`, `PreviewImport`, `CommitImport` fazem importação CSV/XLSX com prévia e mapeamento. | `BoardOperationsService`, `Views/BoardOperations/` |
| `BoardsController.cs` | Sessão e acesso aos dados/ações do quadro ou tarefa | `Index`, `Create`, `Details`, `UpdateBoard`, `DeleteBoard`, `RestoreBoard`, `PermanentlyDeleteBoard` listam e mantêm projetos. `CreateTask`, `CreateSubtask`, `UpdateTask`, `MoveTask`, `UpdateTaskSchedule`, `DeleteTask`, `RestoreTask`, `PermanentlyDeleteTask`, `ArchiveAndPermanentlyDeleteTask` mantêm tarefas. `AddComment`, `UpdateComment`, `DeleteComment`, `CommentAttachment`, `AddTaskFile`, `TaskFile` tratam conversa e arquivos. `AddTimeLog`, `AddChecklistItem`, `ToggleChecklistItem`, `DeleteChecklistItem` tratam horas e checklist. | `BoardService`, `Views/Boards/` e modais compartilhados |
| `DashboardController.cs` | Sessão | `Index` direciona todos os perfis a Activities/Index. | Redirecionamento |
| `ExecutiveController.cs` | `ManagerOrAdmin` | `Index` agrega desempenho, carga, custo e margem por intervalo de meses. | `ReportingService`, `Views/Executive/` |
| `HomeController.cs` | Sem política explícita | `Index` encaminha à rota padrão e `Error` é usado pelo middleware fora de desenvolvimento. | `Views/Shared/Error.cshtml` |
| `ManagementController.cs` | `ManagerOrAdmin` | `Index` mostra a ocupação mensal por pessoa e o detalhe por semana ou dia. O parâmetro period abre a visão operacional semanal. `Person` abre as tarefas atribuídas à pessoa nos projetos autorizados. `SaveCapacity` salva horas semanais por pessoa. | `WorkManagementService`, `Views/Management/` |
| `NotificationsController.cs` | Sessão | `List` fornece alertas e contagem em JSON, `MarkRead` marca um ou todos como lidos, `Stream` envia mudanças na contagem por SSE. | `WorkManagementService`, topo compartilhado |
| `PlanningController.cs` | `ManagerOrAdmin` | `Index` filtra planejamento por equipe, projeto e período. `AddHoliday`/`DeleteHoliday`, `AddAbsence`/`CancelAbsence` mantêm calendário. `CaptureBaseline` salva referência. `AddDependency`/`DeleteDependency` mantêm vínculos de portfólio. `SaveTemplate`/`ToggleTemplate` e `SaveRecurring`/`UpdateRecurring`/`ToggleRecurring` mantêm modelos e recorrências. | `EnterpriseService`, `Views/Planning/` |
| `ReportsController.cs` | `ManagerOrAdmin` | `Index` filtra indicadores por mês, equipe e pessoa. `Export` gera XLSX via ClosedXML. | `ReportingService`, `Views/Reports/` |
| `ScheduleController.cs` | `ManagerOrAdmin` | `Index` mostra a linha do tempo corporativa. `Calendar` mostra o calendário mensal por equipe e pessoa. | `WorkManagementService`, `Views/Schedule/` |
| `SearchController.cs` | Sessão | `Index` devolve resultados JSON de tarefas, comentários e arquivos, a partir de dois caracteres. | `EnterpriseService.SearchAsync`, topo compartilhado |
| `SettingsController.cs` | Sessão | `Index` mostra perfil, `UpdateProfile` salva nome, `UpdateNotifications` altera preferências e `ChangePassword` valida e troca senha. | `WorkspaceService`, `WorkManagementService`, `AuthService`, `Views/Settings/` |
| `SlaJobsController.cs` | Token de configuração | `POST /internal/jobs/sla` executa notificações de SLA. A autenticação usa o token dedicado da chamada. | `SlaAlertRunner` e `SupabaseSlaAlertStore` |
| `WorkController.cs` | Sessão | `Index` monta Meu trabalho. `Handoff` repassa etapa, `Respond` conclui atribuição, `ReturnWithQuestion` devolve com dúvida e `FinishTesting` encerra a rodada. `DeleteDependency` remove vínculos de tarefa existentes; o cadastro pelo modal foi retirado. | `WorkManagementService`, `Views/Work/` e modal da tarefa |

## Serviços

| Arquivo em `Services/` | Responsabilidade |
|---|---|
| `SupabaseClientFactory.cs` | Cria clientes anônimo, autenticado e privilegiado. Compartilha o cliente autenticado e a sessão renovada dentro da requisição. |
| `AuthService.cs` | Login Supabase, validação de perfil ativo, logout, solicitação de recuperação, redefinição e troca de senha. |
| `BoardService.cs` | CRUD e detalhes de quadro, tarefas e subtarefas, movimentação e reagendamento, arquivamento/restauração, histórico, conversa, anexos, arquivos, checklist e apontamentos. A lista em `Views/Boards/Index.cshtml` usa `BoardListItem` com o resumo de `list_board_summaries` e o quadro completo quando já acessível pela consulta habitual. Orquestra RPCs atômicas e armazenamento privado. |
| `BoardOperationsService.cs` | Escopo de gestão, colunas e WIP, ações em massa, espelhos, dependências entre projetos e importação. |
| `WorkspaceService.cs` | Perfil, organização, equipes, clientes, usuários e taxas. Mantém o editor de automação por projeto. |
| `WorkManagementService.cs` | Monta Meu trabalho, preferências/notificações e chama RPCs de atribuição e revisão. Calcula carga e riscos no Painel de gestão, delimita o acesso ao detalhe por pessoa e monta o cronograma. Persiste capacidade e dependências de tarefa. |
| `EnterpriseService.cs` | Agrega visão de planejamento, capacidade, prazos e custos. Mantém calendário, baselines, dependências de portfólio, modelos e recorrências. Chama `search_workspace`. |
| `BillingService.cs` | Agrega contratos, horas e faturas. Orquestra revisão, geração, transição, reabertura, estorno e limpezas específicas pelas RPCs financeiras. |
| `ReportingService.cs` | Consolida dados de projetos, tarefas, equipe e horas para indicadores e painel executivo. |

## Models

Entidades `BaseModel` mapeiam contratos PostgREST por atributos `[Table]`, `[Column]` e `[PrimaryKey]`. View models agregam os dados para as telas. Observe unidades e nulabilidade ao mudar um model persistido.

| Arquivo em `Models/` | Tipos e finalidade |
|---|---|
| `Board.cs` | `Board` → `boards`, com dono, perfil, planejamento, orçamento e estado. `BoardColumnSetting` representa o JSON de colunas, incluindo WIP. |
| `PulseTask.cs` | `PulseTask` → `tasks`, com quadro, coluna, estado de fluxo, datas, executor e responsável final, bloqueio, SLA, subtarefa, recorrência, esforço e `RowVersion`. |
| `ActivityLog.cs` | `ActivityLog` → `activity_log`, eventos de auditoria do quadro/tarefa. |
| `BoardDetailsViewModel.cs` | `BoardDetailsViewModel` agrega tarefas ativas/arquivadas, colunas, pessoas, clientes, conversa, horas, checklists, dependências internas/externas, arquivos e modelos. Expõe permissões para apresentação. |
| `Column.cs` | `Column`, agrupador de tarefas da interface do quadro. |
| `ErrorViewModel.cs` | `ErrorViewModel`, carrega o identificador da requisição na tela de erro. |
| `WorkspaceModels.cs` | `Profile` → `profiles`, `Team` → `teams`, `UserRate` → `user_rates`, `ClientAccount` → `clients`, `TimeLog` → `time_logs`, `TaskCollaborator` → `task_collaborators`, `TaskComment` → `task_comments`, `TaskCommentAttachment` → `task_comment_attachments`, `TaskChecklist` → `task_checklists`, `AutomationRule` → `automations`. `CommentImageUpload`, `CommentAttachmentContent` e `TaskCommentSubmissionResult` transportam bytes/metadados ou resultado da gravação. |
| `WorkManagementModels.cs` | `UserNotification` → `notifications`, `TaskAssignment` → `task_assignments`, `TaskFollower` → `task_followers`, `TaskDependency` → `task_dependencies`, `WorkSchedule` → `work_schedules`, `ClientContract` → `client_contracts`, `BillingInvoice` → `billing_invoices`, `BillingInvoiceItem` → `billing_invoice_items`, `CompanyHoliday` → `company_holidays`, `UserAbsence` → `user_absences`, `ProjectBaseline` → `project_baselines`, `PortfolioDependency` → `portfolio_dependencies`, `TaskTemplate` → `task_templates`, `RecurringTaskRule` → `recurring_task_rules`, `TaskMention` → `task_mentions`, `TaskFile` → `task_files`, `NotificationPreference` → `notification_preferences`. `WorkspaceSearchResult` é resultado da RPC de busca. `MyWorkViewModel`, `ManagementViewModel`, `ManagementPersonWorkload`, `ScheduleRow`, `CompanyScheduleViewModel` e `BillingViewModel` alimentam as telas correspondentes. |
| `BoardOperationsModels.cs` | `TaskFieldHistory` → `task_field_history` e `TaskFieldMirror` → `task_field_mirrors`. `BoardOperationsViewModel`, `AutomationEditorViewModel` e `BoardImportPreviewViewModel` atendem operações, automação e prévia. |
| `WorkspaceViewModels.cs` | `AdminViewModel`, `SettingsViewModel`, `ReportRow`, `ReportContributorRow`, `ReportsViewModel`, `ExecutiveMetric` e `ExecutiveViewModel` alimentam organização, perfil e relatórios. |
| `EnterpriseViewModels.cs` | `EnterprisePlanningViewModel`, `PlanningBoardMetric`, `PerformancePersonMetric` e `ProjectFinancialMetric` representam indicadores do planejamento. |

O painel usa `ManagementViewModel` e `ManagementPersonWorkload` para os indicadores por período. `ManagementPersonViewModel` reúne pessoa, capacidade e tarefas para o detalhe.

## Regras, segurança e interface

| Arquivo ou área | Responsabilidade |
|---|---|
| `Domain/WorkRules.cs` | `WorkRules` calcula capacidade, utilização, acurácia e seleciona tarefas-folha. `BillingRules` trata valor e estados financeiros. `PlanningRules` valida dados e relações de planejamento. `CriticalPathRules` calcula caminho crítico. |
| `Domain/TaskCompletionRules.cs` | Decide se uma atribuição conclui a atividade ou retorna à pessoa anterior e monta o plano da cadeia para a operação transacional. |
| `Security/PulsePolicies.cs` | Nomes de políticas MVC. Os papéis exigidos são configurados em `Program.cs`. |
| `Security/CurrentSessionCookieEvents.cs` | Revalida identidade e perfil no banco, atualiza papel/equipe no cookie e rejeita sessões inválidas. |
| `Views/Shared/` | Layout, topo com busca/notificações, navegação para desktop/móvel, feed de histórico e modais de projeto, tarefa e exclusão. |
| `Views/Boards/Details.cshtml` e parciais `_TableBoard`/`_GanttBoard` | Composição do quadro e das visualizações, com modal `_TaskDetailsModal`. |
| `Views/Planning/` | Painel com parciais de visão geral, capacidade, prazos e modelos/recorrências. |
| `Views/Management/` | Painel de gestão com filtros, cartões e barras de carga. O detalhe agrupa tarefas por projeto e permite editar capacidade semanal. |
| `wwwroot/js/boards.js` | Abas, filtros, Kanban com arraste, formulários AJAX, antiforgery, modais e exclusão. Depois da renderização inicial pelo servidor, atualiza cartões, linhas e métricas quando o usuário troca os filtros. Persiste ciclo e pessoa na URL, inclusive valores vazios para as opções abrangentes. Na aba Conversa e execução, carrega as listas da tarefa, seleciona a mensagem respondida e atualiza o progresso do checklist após confirmar a gravação. |
| `wwwroot/js/gantt-advanced.js` | Gantt do quadro, filtros, indicadores, dependências e reagendamento. |
| `wwwroot/js/schedule.js` | Renderiza o DHTMLX Gantt em modo de consulta, com projetos expansíveis, botão Hoje e escalas Semana/Mês. Aplica os filtros e o destaque de caminho crítico recebidos do PulseBoard. |
| `wwwroot/lib/dhtmlx-gantt/` | Distribuição local do DHTMLX Gantt Community 10.1.0 (MIT), usada apenas no Cronograma. |
| `wwwroot/js/board-operations.js` | Interações da tela de operações do projeto. |
| `wwwroot/css/site.css` | Folha de estilos compartilhada carregada pelo layout, junto de Tailwind, Lucide e dos estilos do Frappe Gantt via CDN. |

`wwwroot/lib/fullcalendar/` serve o calendário do Cronograma. `wwwroot/lib/echarts/` serve os gráficos da ocupação mensal em Gestão.

`Views/Boards/_TableBoard.cshtml` usa `Activities/Save` para editar células da tabela do quadro. `BoardDetailsViewModel.Teams` recebe equipes acessíveis pela sessão em `BoardService`; `boards.js` mantém os filtros, apresenta erros e recarrega o quadro após salvar para sincronizar cartões, métricas e detalhes.

As grades e o modal de detalhes exibem SLA para atividades classificadas como Suporte ou com SLA anterior. `PulseTask.SlaDueAtBrasilia` converte o vencimento de UTC para Brasília. As dependências de implantação estão em [Operação e validação](operacao.md#render).

`Domain/SlaRules.cs` contém os cálculos portáveis de horário útil e níveis de alerta. O [guia de operação](operacao.md#render) documenta a configuração opcional do executor C#.

`Domain/SlaAlertProcessor.cs` prepara em C# o destinatário e a chave de cada alerta, incluindo prazo, revisão e versão esperados. A RPC de gravação aplica o plano de forma atômica.

`Services/SlaAlertRunner.cs` percorre candidatos por uma interface de persistência e executa os planos calculados em C#. O endpoint interno e `SlaAlertBackgroundService` usam esse runner.

`SupabaseSlaAlertStore` monta os candidatos e chama `apply_sla_alert_plan`. O adaptador lê `sla_due_at` do JSON original do PostgREST e envia o prazo em ISO 8601 com os microssegundos, para a RPC conferir o vencimento exato. O serviço em segundo plano aguarda implantação e validação no servidor próprio.

`SlaJobsController` protege a execução por `SlaJob:Token` e `.github/workflows/sla-alerts.yml` define a chamada com segredo próprio. A chave de serviço fica no servidor. A autenticação da chamada agendada é independente da sessão e do antiforgery dos formulários.

`SlaDeadlineService` calcula o vencimento em C# a partir dos feriados aplicáveis, usado pela grade e pela edição de detalhes. `update_task_with_sla_plan` aplica a edição e o prazo atomicamente. A RPC `apply_sla_deadline_plan`, usada por essa operação, está presente no Supabase PulseBoard.

`SlaAlertBackgroundService` pode executar `SlaAlertRunner` no processo do PulseBoard. `Program.cs` registra o serviço apenas com `SlaJob:RunInProcess` habilitado. Cada execução resolve seu próprio escopo de serviços e usa o adaptador de persistência existente.

`Domain/DueReminderRules.cs` decide os lembretes de vencimento e produz as mesmas chaves diárias do cron legado. `Services/DueReminderService.cs` pagina candidatas e envia planos às RPCs restritas ao servidor. `Services/DueReminderBackgroundService.cs` roda ao iniciar e a cada dez minutos quando habilitado. A central usa o mesmo serviço com escopo do usuário autenticado quando a configuração de transição está ativa.

WorkManagementService.Monthly.cs calcula MonthlyOccupation. Views/Management/Monthly.cshtml e wwwroot/js/management-occupation.js exibem a matriz e o comparativo com Apache ECharts 6.0.0 distribuído em wwwroot/lib/echarts (LICENSE e NOTICE).

ScheduleController.Calendar, CalendarViewModel e Views/Schedule/Calendar.cshtml exibem calendário mensal com FullCalendar 6.1.15 em wwwroot/lib/fullcalendar.

Views/Schedule/_ScheduleTabs.cshtml compõe a navegação entre Calendar e Index. O menu usa Calendar como entrada principal.

WorkManagementService.Testing.cs valida o envio e o resultado de testes. Views/Work/_TestActions.cshtml e Views/Shared/_TaskDetailsModal.cshtml permitem devolver o teste com OK ou correções; ambos retornam a atividade aberta ao remetente. O modal também permite concluir etapas comuns para o responsável atual.

`Domain/RecurringTaskPlanner.cs` decide a ocorrência, a próxima data e a etapa de tarefas recorrentes. `Services/RecurringTaskJob.cs` lista as regras elegíveis e envia planos transacionais ao Supabase. `Domain/BudgetAlertRules.cs` decide o limiar, a mensagem e a faixa de deduplicação do orçamento. `Services/BudgetAlertJob.cs` usa o agregado de custos históricos retornado pelo banco. Ambos são executados por `ScheduledOperationService` quando habilitados.

`TaskHandoffRules` escolhe a atribuição anterior, o modo do repasse e a etapa de origem de um teste. `TaskTestingRules` calcula o resultado e seu retorno. `WorkManagementService.Testing.cs` lê o histórico paginado pela sessão e envia os planos com a versão da atividade. O Planejamento usa `PlanningRules.WouldCreatePortfolioCycle` sobre os vínculos visíveis à sessão.

Na edição de início e fim pela grade, `ActivityDateRules` converte a data civil de Brasília para UTC. `IActivityDateStore` define a gravação condicional e o retorno da versão da tarefa. `Services/SupabaseActivityDateStore.cs` implementa esse contrato com uma atualização da tabela `tasks` pela sessão do usuário.

`Domain/TaskAutomationRules.cs` avalia os gatilhos de etapa, prioridade e atribuição e escolhe os efeitos na ordem fornecida pelo banco. `TaskAutomationRpc` coordena a sondagem com rollback e a execução com plano usando a mesma RPC e a mesma sessão. `SupabaseClientFactory` envia o identificador temporário apenas na chamada em execução. A integração cobre edição de tarefa, Kanban, campos de etapa e responsável na grade, ações em massa, repasse, devolução e início e término de testes.

`InvoiceDraftRules` calcula itens e total do rascunho a partir das taxas históricas. `BillingService` usa `BillingRules` para validar revisão de horas e transições de situação antes de chamar a RPC. As transações financeiras preservam as taxas, os vínculos e o histórico.

Os modais de criação e edição compartilham a lista ActivityGrid.Projects com as grades. A edição preserva outros campos personalizados e valores legados da classificação. A seleção de Suporte libera o campo de SLA no modal.

O modal oferece atalhos para arquivar e excluir subtarefas. `SupabaseClientFactory` usa o perfil validado na sessão de cada requisição para autorizar as operações compartilhadas e abrir um cliente de uso exclusivo do servidor quando `WorkspaceOperations:Enabled` está habilitado. Por padrão é usada a sessão do usuário. `BoardService` e `ActivitiesController` usam esse cliente para projetos e tarefas de qualquer equipe. Os dados relacionados, como comentários e apontamentos, continuam consultados com a sessão do usuário.
