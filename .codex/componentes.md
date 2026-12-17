# Catálogo de componentes

## Controllers

A rota convencional é `/{controller}/{action}/{id?}`. `Dashboard/Index` é o destino padrão e redireciona conforme o papel autenticado. As ações de escrita usam POST com antiforgery global. Formulários podem redirecionar com `TempData`; ações usadas por JavaScript podem devolver JSON. Confira o contrato de cada action antes de editar seus consumidores.

| Controller em `Controllers/` | Acesso | Ações e responsabilidade | Serviço e tela |
|---|---|---|---|
| `AdminController.cs` | `AdminOnly` | `Index` abre organização. `SaveTeam`/`DeleteTeam`, `SaveClient`/`DeleteClient` gerem equipes e clientes. `CreateUser`, `UpdateUser`, `DeleteUser`, `ReactivateUser` cadastram, editam, desativam e reativam pessoas. | `WorkspaceService`, `Views/Admin/` |
| `AuthController.cs` | Anônimo | `Login` valida credenciais e cria cookie, `Logout` encerra a sessão, `ForgotPassword` dispara recuperação, `ResetPassword` usa o token de recuperação e `AccessDenied` exibe acesso negado. | `AuthService`, `Views/Auth/` |
| `AutomationsController.cs` | Sessão e gestão do quadro indicado | `Index` abre editor por `boardId`, `Save`, `Toggle`, `Delete` gerem regras daquele projeto. | `WorkspaceService` + `BoardOperationsService`, `Views/Automations/` |
| `BillingController.cs` | `FinanceAccess` | `Index` abre o período. `SaveContract`/`DeleteContract` gerem contratos. `ReviewLog`, `DeletePendingLog`, `ReopenLog` e `ReverseInvoiceAndDeleteLog` tratam horas. `GenerateInvoice`, `UpdateInvoice` e `DeleteCancelledInvoice` tratam faturas. `CleanDemoScenario` usa a rotina SQL específica de limpeza de demonstração. | `BillingService`, `Views/Billing/` |
| `BoardOperationsController.cs` | Sessão, com escopo de gestão por operação | `Index`, `SaveColumns`, `Bulk` operam colunas e tarefas em massa. `AddMirror`/`DeleteMirror`, `AddCrossDependency`/`DeleteCrossDependency` mantêm espelhos e vínculos externos. `Import`, `PreviewImport`, `CommitImport` fazem importação CSV/XLSX com prévia e mapeamento. | `BoardOperationsService`, `Views/BoardOperations/` |
| `BoardsController.cs` | Sessão e acesso aos dados/ações do quadro ou tarefa | `Index`, `Create`, `Details`, `UpdateBoard`, `DeleteBoard`, `RestoreBoard`, `PermanentlyDeleteBoard` listam e mantêm projetos. `CreateTask`, `CreateSubtask`, `UpdateTask`, `MoveTask`, `UpdateTaskSchedule`, `DeleteTask`, `RestoreTask`, `PermanentlyDeleteTask`, `ArchiveAndPermanentlyDeleteTask` mantêm tarefas. `AddComment`, `UpdateComment`, `DeleteComment`, `CommentAttachment`, `AddTaskFile`, `TaskFile` tratam conversa e arquivos. `AddTimeLog`, `AddChecklistItem`, `ToggleChecklistItem`, `DeleteChecklistItem` tratam horas e checklist. | `BoardService`, `Views/Boards/` e modais compartilhados |
| `DashboardController.cs` | Sessão | `Index` direciona gestores e administradores ao Painel de gestão e os demais usuários a Meu trabalho. | Redirecionamento |
| `ExecutiveController.cs` | `ManagerOrAdmin` | `Index` agrega desempenho, carga, custo e margem por intervalo de meses. | `ReportingService`, `Views/Executive/` |
| `HomeController.cs` | Sem política explícita | `Index` redireciona para a entrada por papel, `Privacy` exibe privacidade e `Error` é usado pelo middleware fora de desenvolvimento. | `Views/Home/`, `Views/Shared/Error.cshtml` |
| `ManagementController.cs` | `ManagerOrAdmin` | `Index` mostra o painel por semana, equipe e projeto. `Person` abre as tarefas atribuídas à pessoa nos projetos autorizados. `SaveCapacity` salva horas semanais por pessoa. | `WorkManagementService`, `Views/Management/` |
| `NotificationsController.cs` | Sessão | `List` fornece alertas e contagem em JSON, `MarkRead` marca um ou todos como lidos, `Stream` envia mudanças na contagem por SSE. | `WorkManagementService`, topo compartilhado |
| `PlanningController.cs` | `ManagerOrAdmin` | `Index` filtra planejamento por equipe, projeto e período. `AddHoliday`/`DeleteHoliday`, `AddAbsence`/`CancelAbsence` mantêm calendário. `CaptureBaseline` salva referência. `AddDependency`/`DeleteDependency` mantêm vínculos de portfólio. `SaveTemplate`/`ToggleTemplate` e `SaveRecurring`/`UpdateRecurring`/`ToggleRecurring` mantêm modelos e recorrências. | `EnterpriseService`, `Views/Planning/` |
| `ReportsController.cs` | `ManagerOrAdmin` | `Index` filtra indicadores por mês, equipe e pessoa. `Export` gera XLSX via ClosedXML. | `ReportingService`, `Views/Reports/` |
| `ScheduleController.cs` | `ManagerOrAdmin` | `Index` mostra cronograma corporativo por intervalo. | `WorkManagementService`, `Views/Schedule/` |
| `SearchController.cs` | Sessão | `Index` devolve resultados JSON de tarefas, comentários e arquivos, a partir de dois caracteres. | `EnterpriseService.SearchAsync`, topo compartilhado |
| `SettingsController.cs` | Sessão | `Index` mostra perfil, `UpdateProfile` salva nome, `UpdateNotifications` altera preferências e `ChangePassword` valida e troca senha. | `WorkspaceService`, `WorkManagementService`, `AuthService`, `Views/Settings/` |
| `WorkController.cs` | Sessão | `Index` monta Meu trabalho. `Handoff` repassa etapa, `Respond` conclui ou devolve atribuição, `ReturnWithQuestion` devolve com dúvida e `FinishTesting` registra resultado de teste. `DeleteDependency` remove vínculos de tarefa existentes; o cadastro interno pelo modal foi retirado. | `WorkManagementService`, `Views/Work/` e modal da tarefa |

## Serviços

| Arquivo em `Services/` | Responsabilidade |
|---|---|
| `SupabaseClientFactory.cs` | Cria clientes anônimo, autenticado e privilegiado. Compartilha o cliente autenticado e a sessão renovada dentro da requisição. |
| `AuthService.cs` | Login Supabase, validação de perfil ativo, logout, solicitação de recuperação, redefinição e troca de senha. |
| `BoardService.cs` | CRUD e detalhes de quadro, tarefas e subtarefas, movimentação e reagendamento, arquivamento/restauração, histórico, conversa, anexos, arquivos, checklist e apontamentos. A lista em `Views/Boards/Index.cshtml` usa `BoardListItem` com o resumo de `list_board_summaries` e o quadro completo quando já acessível pela consulta habitual. Orquestra RPCs atômicas e armazenamento privado. |
| `BoardOperationsService.cs` | Escopo de gestão, colunas e WIP, ações em massa, espelhos, dependências entre projetos e importação. |
| `WorkspaceService.cs` | Perfil, organização, equipes, clientes, usuários e taxas. Mantém o editor de automação por projeto. Tem métodos de notificação, enquanto os endpoints da central atual chamam `WorkManagementService`. |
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
| `BoardOperationsModels.cs` | `TaskFieldHistory` → `task_field_history`, `TaskApprovalStep` → `task_approval_steps`, `ApprovalDelegation` → `approval_delegations`, `TaskFieldMirror` → `task_field_mirrors`. `BoardOperationsViewModel`, `AutomationEditorViewModel` e `BoardImportPreviewViewModel` atendem operações, automação e prévia. |
| `WorkspaceViewModels.cs` | `AdminViewModel`, `SettingsViewModel`, `ReportRow`, `ReportContributorRow`, `ReportsViewModel`, `ExecutiveMetric` e `ExecutiveViewModel` alimentam organização, perfil e relatórios. |
| `EnterpriseViewModels.cs` | `EnterprisePlanningViewModel`, `PlanningBoardMetric`, `PerformancePersonMetric` e `ProjectFinancialMetric` representam indicadores do planejamento. |

O painel usa `ManagementViewModel` e `ManagementPersonWorkload` para os indicadores por período. `ManagementPersonViewModel` reúne pessoa, capacidade e tarefas para o detalhe.

## Regras, segurança e interface

| Arquivo ou área | Responsabilidade |
|---|---|
| `Domain/WorkRules.cs` | `WorkRules` calcula capacidade, utilização, acurácia e seleciona tarefas-folha. `BillingRules` trata valor e estados financeiros. `PlanningRules` valida dados e relações de planejamento. `CriticalPathRules` calcula caminho crítico. |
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

`Domain/TaskCompletionRules.cs` decide conclusão ou retorno. `Services/WorkManagementService.Testing.cs` e `Views/Work/_TestActions.cshtml` tratam os resultados de teste.

O modal de detalhes apresenta as ações de conclusão e teste somente ao responsável da atribuição ativa; os formulários usam as ações autenticadas de Work.

ActivitiesController, ActivityGrid, Views/Activities e activity-grid.js implementam a grade; _TableBoard usa a mesma gravação. SlaRules e SlaAlertProcessor decidem o prazo e os alertas; SlaDeadlineService, SlaAlertRunner e SupabaseSlaAlertStore coordenam o acesso transacional. SlaJobsController autentica a chamada agendada.
