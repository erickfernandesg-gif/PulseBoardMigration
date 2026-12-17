# Fluxos e regras de negócio

O [manual do sistema](../MANUAL_DO_SISTEMA.md) descreve as ações do usuário. Aqui estão os pontos de integração que precisam ser conferidos quando uma delas muda.

## Login, organização e preferências

1. `AuthController.Login` chama `AuthService`, que autentica pelo Supabase e exige um `Profile` ativo.
2. A aplicação emite um cookie de oito horas com tokens protegidos, identidade, papel e equipe. `CurrentSessionCookieEvents` revalida o perfil e sincroniza os tokens, papel e equipe. `SupabaseClientFactory` usa a mesma sessão na requisição para chamadas PostgREST.
3. As políticas MVC liberam módulos por papel. Os serviços e o banco verificam o escopo do registro. Por exemplo, no Painel de gestão, um `manager` pode consultar o detalhe de pessoas ativas da própria equipe, com leitura de tarefas pela sessão e RLS.
4. `AdminController` gere pessoas, equipes, clientes e taxas. Desativação de usuário deve refletir em sessões existentes. `SettingsController` usa a sessão para nome, senha e preferências. A recuperação por e-mail usa o token de recuperação do Supabase.
5. A raiz e o login sem destino específico passam por `Dashboard/Index`. O Painel de gestão é a entrada de gestores e administradores. Meu trabalho é a entrada dos demais usuários e continua disponível no menu de gestão. O login preserva o destino quando o usuário veio de um link interno.

## Quadros e tarefas

`Boards/Index` lista os resumos de todos os projetos para perfis ativos, incluindo os arquivados. A consulta `list_board_summaries` usa a sessão do usuário. A tela usa a consulta habitual de quadros para identificar os projetos em que pode oferecer o link de detalhes e os controles existentes.

1. `Boards/Details` carrega o `BoardDetailsViewModel`, que alimenta Kanban, tabela, Gantt, modais e histórico. O servidor aplica o filtro inicial de ciclo e pessoa aos cartões, linhas e contadores. Sem filtros na URL, seleciona o ciclo atual e o usuário da sessão entre as pessoas disponíveis. O filtro de pessoa considera atribuições e colaborações. Colunas são configuradas no JSON do projeto, com cor, título e limite WIP.
2. Criação, edição, movimentação e reagendamento passam por `BoardService` e RPCs. Preserve a ordenação, o contrato de parâmetros e os checks de `row_version` na edição e no Gantt. Uma versão desatualizada deve resultar em conflito em vez de sobrescrever uma mudança.
   Após salvar a edição de uma atividade, `boards.js` fecha o modal e recarrega o quadro com a visualização e os filtros selecionados. A URL perde os parâmetros que abririam o modal automaticamente. Quando a edição falha, o formulário permanece aberto com a mensagem de erro.
3. `PulseTask.Status` é a coluna do quadro. `WorkflowState` representa a fase operacional da tarefa, como `inbox`, `in_progress`, `waiting_review` ou `changes_requested`. `TaskAssignment.Status` é o estado da atribuição, como `pending` ou `accepted`. Elementos da UI e automações dependem dessas distinções.
4. Vínculos entre projetos e checklists pendentes podem impedir a conclusão. Aceite de atribuição e aprovações de entrega foram descontinuados.
5. `DeleteBoard` e `DeleteTask` são ações de arquivamento. Há ações próprias para restauração e exclusão definitiva. Exclusão definitiva de quadro exige dono ou admin e confirmação pelo nome. Exclusão definitiva de tarefa usa `permanently_delete_archived_task`, com caminho para arquivar antes. O banco impede a exclusão de tarefas com apontamentos, inclusive em cascata ao excluir um quadro.

## Meu trabalho, conversa e alertas

1. Atribuir um executor alimenta `task_assignments` e gera alerta. `MyWorkViewModel` agrupa a operação pessoal em atenção, próximas atividades, espera e concluídas a partir da atribuição, do estado da tarefa e dos seguidores.
2. A atribuição fica disponível diretamente. Ao concluir a etapa transferida, a atividade volta aberta à pessoa anterior na coluna atual. Repasses sucessivos voltam pela cadeia; o responsável original pode finalizar. Devolver com dúvida registra a pergunta e muda a atribuição. O executor anterior pode acompanhar como seguidor.
3. `TaskCompletionRules` decide finalizar ou devolver; `apply_task_completion_plan` verifica o plano e executa a mudança atomicamente. Não há aceite final de entrega. As rotinas SQL devem manter atribuição, tarefa, seguidores e alertas consistentes na mesma operação. O SQL usa o autor da recorrência para gerar atribuição quando o cron executa sem JWT de usuário.
4. `BoardService` gerencia comentários, imagens, arquivos, versões e checklist. Busca no topo chama `Search/Index`, com consulta por RPC. Downloads consultam primeiro os metadados acessíveis pela sessão e usam o Storage privado no servidor.
5. A central chama `Notifications/List` e `MarkRead`. `Stream` consulta a cada cinco segundos e emite mudanças na contagem de pendências. `WorkManagementService` aplica as preferências de notificação e chama `ensure_due_notifications` ao carregar alertas habilitados.

## Operações, planejamento e indicadores

- No quadro, `BoardOperationsService` mantém colunas, WIP, espelhos, vínculos externos e ações em massa. Importação passa por arquivo, prévia, escolha das colunas e confirmação. Confira o formulário e o payload de confirmação ao alterar esse caminho.
- A automação de mudança de status pertence ao projeto e usa `automations.board_id`. Regras globais legadas foram desativadas por migração. As regras de SLA se aplicam ao perfil de suporte (`service`). O relógio útil documentado no SQL opera das 9h às 18h em `America/Sao_Paulo`, desconsiderando fins de semana e feriados aplicáveis.
- `PlanningController` e `EnterpriseService` compõem o Planejamento avançado, acessível pelo painel. Um modelo preenche dados de tarefa. Recorrências geram tarefas automaticamente no banco de forma idempotente. Prazos e vínculos permite capturar uma baseline transacional e registrar dependências entre projetos com tipo, defasagem e proteção contra ciclos. Pré-requisitos entre atividades do mesmo projeto foram descontinuados.
- `ManagementController` abre na semana atual, com navegação entre a semana anterior e a próxima e filtros de equipe (admin) e projeto. A carga usa estimativas proporcionais de tarefas-folha e capacidade efetiva com feriados e ausências. A capacidade é total mesmo com projeto filtrado. Na semana atual, atrasos já acumulados e bloqueios ainda abertos também aparecem. Entregas no prazo usam a data de conclusão do período e consideram tarefas com prazo.
- No detalhe, o gestor vê tarefas atribuídas e não arquivadas da pessoa em todos os projetos visíveis, sem os filtros do painel. O escopo por pessoa vale também para a edição de capacidade. `ScheduleController` mostra a linha do tempo corporativa com projetos, tarefas e vínculos. Ambos usam `WorkManagementService`.
- O Cronograma fica em Projetos e recebe somente as tarefas que a sessão pode consultar no período. O Gantt Community abre em Semana, permite alternar para Mês e expandir projetos. A barra e o título abrem a tarefa de origem. **Hoje** rola até a data atual ou volta ao período padrão se ela estiver fora do recorte. Expandir **Caminho crítico e vínculos** revela dependências e realces calculados no servidor. Recolher a seção limpa o filtro exclusivo de caminho crítico.
- `ReportingService` consolida indicadores e painel executivo. `Reports/Export` exporta os dados filtrados via ClosedXML. Capacidade, utilização, acurácia e agregação de esforço por tarefas-folha têm regras em `Domain/WorkRules.cs`.

## Apontamentos, contratos e faturas

1. `Boards/AddTimeLog` registra o trabalho na tarefa. O faturamento consulta as horas, com seus estados e valores históricos, além dos contratos por cliente/projeto.
2. `Billing/ReviewLog` aprova ou rejeita. Há operações específicas para reabrir hora aprovada e excluir hora pendente. O estorno com exclusão segue sua própria RPC. Preserve a relação entre item de fatura e apontamento.
3. `generate_billing_invoice` calcula e vincula os itens de forma transacional. `update_billing_invoice_status` valida as transições. Cancelar um rascunho libera seus apontamentos. Faturas emitidas/pagas têm regras próprias e exigem o fluxo explícito de estorno para correções aplicáveis.
4. `BillingRules` contém cálculos e regras de domínio usados pela aplicação. A RPC financeira e seus privilégios são a referência para a execução da transição no banco.

Em uma rodada de teste, o testador registra OK ou descreve correções em Meu trabalho. Ambos os resultados retornam a atividade aberta ao remetente e à coluna de origem, com o resultado na conversa. A transição é protegida por `finish_task_test`.

Nos detalhes da demanda, o responsável atual pode executar as mesmas ações de conclusão e teste de Meu trabalho. Após o formulário, o redirecionamento é restrito a caminhos locais.

O cadastro de pré-requisitos internos foi retirado; os vínculos antigos foram preservados em histórico privado e não bloqueiam atividades. Vínculos entre projetos permanecem em operação.

A grade de atividades e a tabela do quadro permitem editar SLA de atividades classificadas como Suporte. O cálculo do prazo e dos níveis de alerta está em C#, com 9h–18h no fuso de Brasília e feriados da equipe. A edição usa RPC transacional com versão; a rotina agendada usa endpoint autenticado e GitHub Actions.
