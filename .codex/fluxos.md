# Fluxos e regras de negócio

O [manual do sistema](../MANUAL_DO_SISTEMA.md) descreve as ações do usuário. Aqui estão os pontos de integração que precisam ser conferidos quando uma delas muda.

## Login, organização e preferências

1. `AuthController.Login` chama `AuthService`, que autentica pelo Supabase e exige um `Profile` ativo.
2. A aplicação emite um cookie de oito horas com tokens protegidos, identidade, papel e equipe. `CurrentSessionCookieEvents` revalida o perfil e sincroniza os tokens, papel e equipe. `SupabaseClientFactory` usa a mesma sessão na requisição para chamadas PostgREST.
3. As políticas MVC liberam módulos por papel. Os serviços e o banco verificam o escopo do registro. Por exemplo, no Painel de gestão, um `manager` pode consultar o detalhe de pessoas ativas da própria equipe, com leitura de tarefas pela sessão e RLS.
4. `AdminController` gere pessoas, equipes, clientes e taxas. Desativação de usuário deve refletir em sessões existentes. `SettingsController` usa a sessão para nome, senha e preferências. A recuperação por e-mail usa o token de recuperação do Supabase.
5. A raiz e o login sem destino específico passam por `Dashboard/Index`. A entrada autenticada é a grade geral em /Activities. Cada aba filtra as tarefas acessíveis pela sessão. O login preserva o destino quando o usuário veio de um link interno.

## Quadros e tarefas

`Boards/Index` lista os resumos de todos os projetos para perfis ativos, incluindo os arquivados. A consulta `list_board_summaries` usa a sessão do usuário. A tela usa a consulta habitual de quadros para identificar os projetos em que pode oferecer o link de detalhes e os controles existentes.

1. `Boards/Details` carrega o `BoardDetailsViewModel`, que alimenta Kanban, tabela, Gantt, modais e histórico. O servidor aplica o filtro inicial de ciclo e pessoa aos cartões, linhas e contadores. Sem filtros na URL, seleciona o ciclo atual e o usuário da sessão entre as pessoas disponíveis. O filtro de pessoa considera atribuições e colaborações. Colunas são configuradas no JSON do projeto, com cor, título e limite WIP.
2. Criação, edição, movimentação e reagendamento passam por `BoardService` e RPCs. Preserve a ordenação, o contrato de parâmetros e os checks de `row_version` na edição e no Gantt. Uma versão desatualizada deve resultar em conflito em vez de sobrescrever uma mudança.
   Após salvar a edição de uma atividade, `boards.js` fecha o modal e recarrega o quadro com a visualização e os filtros selecionados. A URL perde os parâmetros que abririam o modal automaticamente. Quando a edição falha, o formulário permanece aberto com a mensagem de erro.
3. `PulseTask.Status` é a coluna do quadro. `WorkflowState` representa a fase operacional da tarefa, como `inbox`, `in_progress`, `waiting_review` ou `changes_requested`. `TaskAssignment.Status` é o estado da atribuição, como `pending` ou `accepted`. Elementos da UI e automações dependem dessas distinções.
4. Vínculos entre projetos e checklists pendentes podem impedir a conclusão. Aprovações de entrega e aceite de atribuição foram descontinuados; o resultado da rodada de testes permanece.
5. Com operações compartilhadas habilitadas, o C# autoriza usuários ativos a criar, arquivar, restaurar e excluir projetos ou tarefas de qualquer equipe e a mover tarefas no Kanban e nas grades. A exclusão definitiva do projeto exige seu nome. A de tarefa exige arquivamento. As verificações de integridade protegem horas e dependências ativas na transação. Ao recusar a exclusão de um projeto por horas ou dependências externas, a lista de projetos exibe o motivo em português. Para tarefas e subtarefas, a confirmação de remoção abre uma mensagem com o motivo da recusa. A dependência ativa pode impedir o arquivamento, enquanto as horas impedem a exclusão definitiva. Com a opção desligada, são usados a sessão, as permissões e os contratos anteriores. As permissões de configuração e faturamento seguem os fluxos próprios.

## Meu trabalho, conversa e alertas

Na aba Conversa e execução, o botão Responder preenche o vínculo com a mensagem original no formulário. O histórico exibe a referência quando disponível. O checklist atualiza marcação e progresso após a confirmação de Boards/ToggleChecklistItem. Os formulários de apontamento, subtarefa e arquivo começam recolhidos, junto das respectivas listas.

1. Atribuir um executor alimenta `task_assignments` e gera alerta. `MyWorkViewModel` agrupa a operação pessoal em atenção, próximas atividades, espera e concluídas a partir da atribuição, do estado da tarefa e dos seguidores.
2. A atribuição fica disponível imediatamente. Na conclusão de uma etapa recebida de outra pessoa, a tarefa volta aberta ao responsável anterior, mantendo a coluna atual. Repasses encadeados retornam pela sequência anterior; o responsável original pode concluir a atividade. Se a pessoa anterior estiver inativa, transfira a atividade a outro responsável. Handoff informa próximo usuário, etapa, prazo, esforço e orientações. Devolver com dúvida registra a pergunta e muda a atribuição. O executor anterior pode acompanhar como seguidor.
3. Não há aceite final de entrega. As rotinas SQL devem manter atribuição, tarefa, seguidores e alertas consistentes na mesma operação. O SQL usa o autor da recorrência para gerar atribuição quando o cron executa sem JWT de usuário.
   Na versão local, `WorkManagementService.RespondAssignmentAsync` carrega a atribuição, a tarefa e o histórico acessíveis pela sessão; `TaskCompletionRules` decide finalizar ou devolver e identifica a cadeia. `apply_task_completion_plan` confere o plano, a autorização e `row_version` sob bloqueio, e aplica a transição em uma transação. `respond_task_assignment` continua instalado para a aplicação publicada anterior; ele mantém sua regra legada até a publicação e revisão de compatibilidade.
4. `BoardService` gerencia comentários, imagens, arquivos, versões e checklist. Busca no topo chama `Search/Index`, com consulta por RPC. Downloads consultam primeiro os metadados acessíveis pela sessão e usam o Storage privado no servidor.
5. A central chama `Notifications/List` e `MarkRead`. `Stream` consulta a cada cinco segundos e emite mudanças na contagem de pendências. A leitura da central usa a sessão e RLS. Com `DueReminders:UseCSharpInNotifications`, `WorkManagementService` executa a regra C# apenas para o usuário autenticado. Durante a transição, sem essa configuração, a central usa `ensure_due_notifications`.

Os lembretes de vencimento usam uma janela de 24 horas corridas. Um prazo anterior ao instante da verificação gera **Tarefa atrasada**. Um prazo entre esse instante e menos de 24 horas à frente gera **Prazo próximo**. A regra considera o executor e o responsável pela atividade, perfis ativos e as preferências de avisos no aplicativo e de prazo. A chave diária usa a data em Brasília, por tipo, tarefa e destinatário. Uma mesma pessoa nos dois papéis recebe um único aviso daquele tipo no dia.

## Operações, planejamento e indicadores

- No quadro, `BoardOperationsService` mantém colunas, WIP, espelhos, vínculos externos e ações em massa. Importação passa por arquivo, prévia, escolha das colunas e confirmação. Confira o formulário e o payload de confirmação ao alterar esse caminho.
- Automações de etapa, prioridade e atribuição pertencem ao projeto em `automations.board_id`. Com o modo C# habilitado, o servidor avalia as regras usando os valores antes e depois da ação original. As automações da mesma atualização seguem a ordem fornecida pelo banco e suas próprias mudanças não disparam uma segunda cascata. O banco aplica os efeitos dentro da gravação original, incluindo histórico, avisos e espelhamento. Na versão local, a classificação de atividade `Suporte` permite informar SLA, independentemente do perfil do quadro; SLAs existentes continuam editáveis. O relógio útil opera das 9h às 18h em `America/Sao_Paulo`, desconsiderando fins de semana e feriados da equipe proprietária.
- `PlanningController` e `EnterpriseService` compõem o Planejamento avançado, acessível pelo painel. Um modelo preenche dados de tarefa. Recorrências geram tarefas automaticamente no banco de forma idempotente. Prazos e vínculos permite capturar uma baseline transacional e registrar dependências entre projetos com tipo, defasagem e proteção contra ciclos. Pré-requisitos entre atividades do mesmo projeto foram descontinuados.
- `ManagementController` abre na ocupação mensal. O detalhe respeita o escopo de gestão e os filtros da matriz. Agrupa tarefas-folha por executor e estimativa vigente, e time_logs por autor e log_date. Semanas começam na segunda e terminam no domingo, recortadas pelo mês. A visão operacional semanal abre na semana atual, com navegação entre a semana anterior e a próxima e filtros de equipe (admin) e projeto. A carga usa estimativas proporcionais de tarefas-folha e capacidade efetiva com feriados e ausências. A capacidade é total mesmo com projeto filtrado. Na semana atual, atrasos já acumulados e bloqueios ainda abertos também aparecem. Entregas no prazo usam a data de conclusão do período e consideram tarefas com prazo.
- No detalhe, o gestor vê tarefas atribuídas e não arquivadas da pessoa em todos os projetos visíveis, sem os filtros do painel. O escopo por pessoa vale também para a edição de capacidade. `ScheduleController` mostra a linha do tempo corporativa com projetos, tarefas e vínculos. Ambos usam `WorkManagementService`.
- O Cronograma fica em Projetos e recebe somente as tarefas que a sessão pode consultar no período. O Gantt Community abre em Mês, permite alternar para Semana ou Trimestre e expandir projetos. A barra e o título abrem a tarefa de origem. **Hoje** rola até a data atual ou volta ao período padrão se ela estiver fora do recorte. Expandir **Caminho crítico e vínculos** revela dependências e realces calculados no servidor. Recolher a seção limpa o filtro exclusivo de caminho crítico.
- `ReportingService` consolida indicadores e painel executivo. `Reports/Export` exporta os dados filtrados via ClosedXML. Capacidade, utilização, acurácia e agregação de esforço por tarefas-folha têm regras em `Domain/WorkRules.cs`.

## Apontamentos, contratos e faturas

1. `Boards/AddTimeLog` registra o trabalho na tarefa. O faturamento consulta as horas, com seus estados e valores históricos, além dos contratos por cliente/projeto.
2. `Billing/ReviewLog` aprova ou rejeita. Há operações específicas para reabrir hora aprovada e excluir hora pendente. O estorno com exclusão segue sua própria RPC. Preserve a relação entre item de fatura e apontamento.
3. `generate_billing_invoice` calcula e vincula os itens de forma transacional. `update_billing_invoice_status` valida as transições. Cancelar um rascunho libera seus apontamentos. Faturas emitidas/pagas têm regras próprias e exigem o fluxo explícito de estorno para correções aplicáveis.
4. `BillingRules` contém cálculos e regras de domínio usados pela aplicação. A RPC financeira e seus privilégios são a referência para a execução da transição no banco.

Em Activities/Index, Detalhes abre Boards/Details com taskId e tab=activity em nova aba. boards.js seleciona a tarefa e a conversa no modal existente.

Activities/Index mantém year e month nos links de equipe. A consulta paginada filtra tasks.target_month no PostgREST por igualdade, prefixo anual (all) ou IS NULL (none). Sem parâmetros, usa a competência atual de São Paulo.

Schedule/Calendar carrega tarefas acessíveis paginadas pela sessão e filtra equipe conforme ActivityGrid, pessoa e período no calendário. Datas isoladas ocupam um dia. O evento abre Boards/Details com taskId. Atividades sem data ficam em lista separada.

O menu Cronograma abre /Schedule/Calendar. As abas compartilhadas ligam Calendar e Index; /Schedule e seus parâmetros from/to continuam abrindo a linha do tempo.

A linha do tempo abre no mês atual em São Paulo e com projetos recolhidos. As escalas Semana e Mês exibem dias com larguras diferentes, Trimestre exibe semanas. Ajustar ao período escolhe escala e rola à primeira atividade filtrada sem mudar as datas consultadas.

O fluxo de teste começa em `Work/Handoff` com `sendForTesting` e termina em `Work/FinishTesting`. `TaskHandoffRules` monta o repasse, a devolução com dúvida e o envio para teste. `TaskTestingRules` valida a rodada, monta o resultado e seleciona o retorno usando o histórico que `TaskCompletionRules` também usa. O banco confere sob bloqueio se versão, sessão, etapa e cadeia ainda correspondem ao plano. Tanto o OK quanto as correções retornam a atividade aberta ao remetente e à coluna de origem. O resultado é registrado na conversa e no histórico. Correções exigem observação. A pessoa responsável pode executar as ações em Meu trabalho ou nos detalhes da demanda. No modal, o redirecionamento é limitado a uma URL local.

Em Boards/MoveTask, erros PostgREST são convertidos em mensagem legível. A falha de arrastar e soltar restaura o cartão e abre um diálogo acessível na tela.

Em Meu trabalho, WaitingTasks com IsInTesting recebem destaque e exibem o executor atual. O indicador usa o marcador da rodada ativa já carregado na tarefa.

O cadastro de pré-requisitos internos foi retirado; os vínculos antigos foram preservados em histórico privado e não bloqueiam atividades. Vínculos entre projetos permanecem em operação.

Na grade geral e na visualização Tabela do quadro, a edição em linha passa por `Activities/Save` com sessão e antiforgery. Para início e fim, `ActivityDateRules` converte a data civil de Brasília para UTC. `IActivityDateStore` grava somente o campo escolhido e devolve a nova versão. No Supabase, o adaptador filtra por ID, `row_version` e tarefa não arquivada, em uma única atualização com a RLS da sessão. Na Tabela do quadro, o recarregamento mantém visão e filtros. Na grade geral, a própria linha recebe a nova versão.

Nas duas grades, selecionar `Suporte` recarrega a linha e permite informar SLA em minutos úteis; a tela de detalhes também permite a edição. A versão local usa a migração `20261215122412_activity_support_sla.sql`, ainda pendente de instalação. Os alertas ocorrem até 60 minutos úteis antes e após o vencimento e são deduplicados por revisão do SLA; o agendamento verifica a cada 15 minutos. A mudança de classificação não apaga SLA existente.

O agendamento de SLA pode rodar no próprio PulseBoard em um servidor que mantenha a aplicação ativa. O executor reutiliza as decisões em C# e a gravação transacional de alertas. Consulte o guia de operação para ativar essa modalidade.

Com o executor local de recorrência habilitado, o C# escolhe a última ocorrência já vencida após uma interrupção, calcula o próximo horário e a data civil no fuso da regra. Se a coluna configurada tiver sido retirada, usa a primeira etapa disponível diferente de concluída. A criação da tarefa e o avanço da regra acontecem juntos no banco.

O serviço de alerta de orçamento usa as taxas de custo guardadas nos apontamentos. O C# compara o consumo ao limiar do projeto e avisa o proprietário ativo com a preferência habilitada. A deduplicação é por faixa de dez pontos percentuais do orçamento.

O resultado da rodada em C# é aplicado sob versão da atividade. Tanto **OK** quanto **Devolver para correção** mantêm a atividade aberta e devolvem ao remetente, na etapa anterior. O C# também escolhe a situação da fatura e monta o rascunho com as taxas históricas. O total é arredondado sobre a soma bruta e cada item é arredondado individualmente, conforme a regra anterior.

No cadastro e na edição da demanda, o campo Projeto permite selecionar a mesma classificação das grades. Alterar a classificação preserva os demais campos personalizados e um SLA anterior. Ao selecionar Suporte, o SLA pode ser preenchido no modal de edição.
