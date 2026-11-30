# Fluxos e regras de negócio

O [manual do sistema](../MANUAL_DO_SISTEMA.md) descreve as ações do usuário. Aqui estão os pontos de integração que precisam ser conferidos quando uma delas muda.

## Login, organização e preferências

1. `AuthController.Login` chama `AuthService`, que autentica pelo Supabase e exige um `Profile` ativo.
2. A aplicação emite um cookie de oito horas com tokens protegidos, identidade, papel e equipe. `CurrentSessionCookieEvents` revalida o perfil e sincroniza os tokens, papel e equipe. `SupabaseClientFactory` usa a mesma sessão na requisição para chamadas PostgREST.
3. As políticas MVC liberam módulos por papel. Os serviços e o banco verificam o escopo do registro. Por exemplo, `manager` abre a Central de gestão, mas uma operação sobre outro projeto pode ser barrada pelo banco.
4. `AdminController` gere pessoas, equipes, clientes e taxas. Desativação de usuário deve refletir em sessões existentes. `SettingsController` usa a sessão para nome, senha e preferências. A recuperação por e-mail usa o token de recuperação do Supabase.

## Quadros, tarefas e aprovação

1. `Boards/Details` carrega o `BoardDetailsViewModel`, que alimenta Kanban, tabela, Gantt, modais e histórico. Colunas são configuradas no JSON do projeto, com cor, título, limite WIP e exigência de aprovação.
2. Criação, edição, movimentação e reagendamento passam por `BoardService` e RPCs. Preserve a ordenação, o contrato de parâmetros e os checks de `row_version` na edição e no Gantt. Uma versão desatualizada deve resultar em conflito em vez de sobrescrever uma mudança.
3. `PulseTask.Status` é a coluna do quadro. `WorkflowState` representa a fase operacional da tarefa, como `inbox`, `in_progress`, `waiting_review` ou `changes_requested`. `TaskAssignment.Status` é o estado da atribuição, como `pending` ou `accepted`. Elementos da UI e automações dependem dessas distinções.
4. Dependências e checklists pendentes podem impedir o avanço. A coluna com aprovação ativa etapas em `task_approval_steps`. A decisão passa por `decide_task_approval` e considera a etapa, o aprovador, substituição ativa e a gestão do projeto conforme o SQL. A aprovação do quadro e o aceite final do handoff têm entradas e regras próprias.
5. `DeleteBoard` e `DeleteTask` são ações de arquivamento. Há ações próprias para restauração e exclusão definitiva. Exclusão definitiva de quadro exige dono ou admin e confirmação pelo nome. Exclusão definitiva de tarefa usa `permanently_delete_archived_task`, com caminho para arquivar antes. O banco impede a exclusão de tarefas com apontamentos, inclusive em cascata ao excluir um quadro.

## Meu trabalho, conversa e alertas

1. Atribuir um executor alimenta `task_assignments` e gera alerta. `MyWorkViewModel` agrupa a operação pessoal em atenção, próximas atividades, espera e concluídas a partir da atribuição, do estado da tarefa e dos seguidores.
2. O executor aceita, recusa com motivo ou conclui sua etapa. Handoff informa próximo usuário, etapa, prazo, esforço e, quando aplicável, critérios e responsável pelo aceite. Devolver com dúvida registra a pergunta e muda a atribuição. O executor anterior pode acompanhar como seguidor.
3. O aceite final usa `review_task` para aprovar ou solicitar ajustes. As rotinas SQL devem manter atribuição, tarefa, seguidores e alertas consistentes na mesma operação. O SQL usa o autor da recorrência para gerar atribuição quando o cron executa sem JWT de usuário.
4. `BoardService` gerencia comentários, imagens, arquivos, versões e checklist. Busca no topo chama `Search/Index`, com consulta por RPC. Downloads consultam primeiro os metadados acessíveis pela sessão e usam o Storage privado no servidor.
5. A central chama `Notifications/List` e `MarkRead`. `Stream` consulta a cada cinco segundos e emite mudanças na contagem de pendências. `WorkManagementService` aplica as preferências de notificação e chama `ensure_due_notifications` ao carregar alertas habilitados.

## Operações, planejamento e indicadores

- No quadro, `BoardOperationsService` mantém colunas, WIP, aprovações, substituições, espelhos, vínculos externos e ações em massa. Importação passa por arquivo, prévia, escolha das colunas e confirmação. Confira o formulário e o payload de confirmação ao alterar esse caminho.
- A automação de mudança de status pertence ao projeto e usa `automations.board_id`. Regras globais legadas foram desativadas por migração. As regras de SLA se aplicam ao perfil de suporte (`service`). O relógio útil documentado no SQL opera das 9h às 18h em `America/Sao_Paulo`, desconsiderando fins de semana e feriados aplicáveis.
- `PlanningController` e `EnterpriseService` compõem o planejamento com feriados, ausências, baselines, vínculos de portfólio, modelos e recorrências. Baseline é uma captura transacional. Dependência de portfólio tem tipo, defasagem e proteção contra ciclos. Recorrências são geradas pelo banco de forma idempotente.
- `ManagementController` trabalha com capacidade semanal por pessoa e carga da equipe. `ScheduleController` mostra a linha do tempo corporativa com projetos, tarefas, marcos e vínculos. Ambos usam `WorkManagementService`. Separe dependência de portfólio (planejamento) de pré-requisito de tarefa (bloqueio operacional) ao conferir um problema de datas.
- `ReportingService` consolida indicadores e painel executivo. `Reports/Export` exporta os dados filtrados via ClosedXML. Capacidade, utilização, acurácia e agregação de esforço por tarefas-folha têm regras em `Domain/WorkRules.cs`.

## Apontamentos, contratos e faturas

1. `Boards/AddTimeLog` registra o trabalho na tarefa. O faturamento consulta as horas, com seus estados e valores históricos, além dos contratos por cliente/projeto.
2. `Billing/ReviewLog` aprova ou rejeita. Há operações específicas para reabrir hora aprovada e excluir hora pendente. O estorno com exclusão segue sua própria RPC. Preserve a relação entre item de fatura e apontamento.
3. `generate_billing_invoice` calcula e vincula os itens de forma transacional. `update_billing_invoice_status` valida as transições. Cancelar um rascunho libera seus apontamentos. Faturas emitidas/pagas têm regras próprias e exigem o fluxo explícito de estorno para correções aplicáveis.
4. `BillingRules` contém cálculos e regras de domínio usados pela aplicação. A RPC financeira e seus privilégios são a referência para a execução da transição no banco.
