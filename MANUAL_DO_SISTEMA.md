# Manual do Sistema — PulseBoard

> Manual técnico-operacional do PulseBoard, baseado na implementação atual em ASP.NET Core MVC (.NET 7) e Supabase.

## 1. Visão geral

O PulseBoard é um sistema de gestão de projetos e trabalho. Ele organiza projetos em quadros, tarefas em etapas configuráveis, pessoas, capacidade, prazos, aprovações e faturamento. O desenho central é: **o aplicativo apresenta e orquestra o trabalho; o Supabase aplica a identidade, as permissões de dados e as regras transacionais críticas**.

```mermaid
flowchart LR
    U[Usuário no navegador] --> MVC[ASP.NET Core MVC]
    MVC -->|sessão do usuário| SB[(Supabase Auth + PostgreSQL)]
    MVC -->|operações administrativas e arquivos privados| SR[Supabase Service Role]
    SR --> ST[Storage privado: task-chat e task-files]
    SB --> RLS[Row Level Security + funções SQL]
```

### Tecnologias

| Camada | Tecnologia / responsabilidade |
|---|---|
| Interface | Razor Views, Tailwind via CDN, Lucide e Frappe Gantt |
| Aplicação | ASP.NET Core MVC em .NET 7 |
| Autenticação | Supabase Auth, convertido em cookie seguro de 8 horas no servidor |
| Dados | PostgreSQL do Supabase, acessado pelo `supabase-csharp` / PostgREST |
| Regras críticas | Funções, gatilhos, índices e políticas RLS no banco |
| Arquivos | Buckets privados `task-chat` e `task-files` no Supabase Storage |
| Exportação | ClosedXML para planilhas Excel |
| Hospedagem prevista | Docker e Render, com health check em `/health` |

## 2. Perfis e permissões

Há três papéis gravados em `profiles.role`.

| Perfil | Acesso principal |
|---|---|
| `user` | Resumos de projetos, atividades e detalhes conforme seu escopo, Meu trabalho, comentários, apontamentos, notificações e perfil. |
| `manager` | Recursos do usuário e acesso a planejamento, gestão da equipe, cronograma, indicadores e faturamento. |
| `admin` | Mesmos módulos gerenciais, com administração de usuários, equipes, clientes e dados organizacionais. |

As páginas de gestão usam as políticas `ManagerOrAdmin`; faturamento usa `FinanceAccess` (hoje concede a `admin` e `manager`). A autorização de telas é uma proteção adicional: as políticas RLS do Supabase continuam limitando as linhas devolvidas ao usuário autenticado.

Quando o ambiente habilita operações compartilhadas, as ações previstas de quadros e atividades podem abranger projetos de outras equipes. Consulte a [auditoria técnica](.codex/auditoria.md) para conferir as diferenças entre esta versão e o ambiente hospedado.

## 3. Mapa da navegação

| Área | Rota | Quem usa | Finalidade |
|---|---|---|---|
| Atividades | `/Activities` | Todos | Grade inicial por competência e equipe. |
| Meu trabalho | `/Work` | Todos | Caixa operacional pessoal: atenção, próximas tarefas, itens aguardando terceiros e concluídas. |
| Projetos | `/Boards` | Usuários com perfil ativo | Lista todos os projetos, permite criar e abre os quadros conforme a permissão de cada usuário. |
| Detalhe do projeto | `/Boards/Details/{id}` | Participantes | Kanban, tabela ou Gantt; detalhes de cada tarefa. |
| Operações do projeto | `/BoardOperations/Index?id={id}` | Gestor do projeto | Colunas, WIP, espelhos, dependências e ações em massa. |
| Importação | `/BoardOperations/Import?id={id}` | Gestor do projeto | Prévia e importação de `.xlsx` ou `.csv`. |
| Cronograma | `/Schedule/Calendar` | Gestão | Calendário e linha do tempo em abas. A rota `/Schedule` continua abrindo a linha do tempo. |
| Painel de gestão | `/Management` | Gestão | Mostra capacidade, atrasos, bloqueios e entregas no prazo. |
| Planejamento avançado | `/Planning` | Gestão | Calendário, plano de referência, vínculos, modelos e recorrências. Acesso pelo Painel de gestão. |
| Faturamento | `/Billing` | Gestão | Contratos, aprovação de horas e faturas. |
| Indicadores | `/Reports` | Gestão | Indicadores filtráveis e exportação Excel. |
| Painel executivo | `/Executive` | Gestão | Carga, custo, margem e desempenho. |
| Organização | `/Admin` | Administradores | Usuários, equipes, clientes e custo-hora. |
| Meu perfil | `/Settings` | Todos | Nome e preferências de notificação. |

O topo contém busca global (tarefas, comentários e arquivos) e central de notificações. A busca começa com dois caracteres; notificações são atualizadas por Server-Sent Events (SSE), com consulta a cada cinco segundos.

## 4. Estrutura de trabalho

### Projeto (board)

Cada projeto é um registro em `boards`. Tem responsável, descrição, status (`active`, `paused`, `archived`), saúde (`on_track`, `at_risk`, `off_track`, `on_hold`), início/fim planejados, orçamento e uma configuração JSON de colunas.

A página Projetos mostra todos os projetos aos usuários com perfil ativo, inclusive os arquivados. Para um projeto fora do seu escopo, a tela exibe o resumo. Os detalhes e as ações seguem as permissões daquele projeto.

As colunas padrão são Caixa de Entrada, A Fazer, Em Execução, Homologação e Concluído, mas um gestor pode renomeá-las, definir cor, limite WIP . Arquivar é reversível e preserva tarefas, horas, conversas e histórico. Em ambientes com operações compartilhadas habilitadas, qualquer usuário ativo pode criar, arquivar, restaurar e excluir projetos de qualquer equipe. Nos demais ambientes, valem as permissões do projeto. A exclusão definitiva exige confirmar o nome do projeto. A exclusão é bloqueada se houver tarefas com apontamentos de horas ou atividades ativas de outro projeto que dependam de suas tarefas. A lista de projetos exibe o motivo da recusa.

### Tarefa (task)

Uma tarefa pertence a um projeto e possui título, descrição, status/coluna, prioridade, responsável, colaboradores, posição, datas, estimativa, horas apontadas, cliente, SLA de atendimento, campos personalizados, bloqueio, versão de edição e estado de fluxo. A estimativa mede esforço previsto; o SLA mede tempo operacional de atendimento; e o apontamento registra o trabalho efetivamente realizado.

Prioridades aceitas são `low`, `medium`, `high` e `critical`. O sistema normaliza os sinônimos inseridos na tela. Uma tarefa pode conter:

- checklist, que pode impedir a conclusão quando houver itens pendentes;
- subtarefas. Quando a demanda é dividida, a carga planejada passa a ser a soma das subtarefas para não duplicar a estimativa da demanda-pai;
- dependências e dependências entre projetos;
- comentários, respostas, perguntas e menções;
- imagens no chat e arquivos versionados;
- colaboradores, seguidores, histórico de atividade e auditoria por campo;
- apontamentos de tempo.

Alterações concorrentes de tarefa são protegidas por `row_version`: uma edição com versão antiga é recusada, evitando que uma pessoa sobrescreva a alteração de outra sem perceber.

## 5. Fluxo operacional da demanda

O fluxo recomendado é o seguinte:

```mermaid
flowchart TD
    A[Criar projeto e atividade] --> B[Atribuir executor]
    B --> C[Executar e apontar horas]
    C --> D{Precisa de teste?}
    D -->|Sim| E[Enviar para testador]
    E -->|Devolver com correções| C
    E -->|Teste OK| C
    D -->|Não| F
```

1. Crie a atividade e atribua uma pessoa. Ela aparece imediatamente em **Meu trabalho**, sem aceite ou recusa.
2. Registre conversa, arquivos, checklist e horas; transfira a atividade quando necessário. Quem recebe usa **Concluir e devolver** para retornar a atividade aberta à pessoa anterior, na coluna atual. Quem iniciou a cadeia usa **Concluir atividade** quando terminar o trabalho.
   Se outra pessoa alterar a atividade durante a conclusão, atualize a página e confira o estado antes de tentar novamente.
3. Para testar, envie a um testador. Com teste OK ou com correções, a atividade retorna aberta para quem enviou.
4. Para encerrar, conclua a atividade, respeitando vínculos entre projetos e checklist.

### Bloqueios e consistência

- Uma dependência pendente impede a conclusão da atividade dependente.
- Uma lista de verificação pendente impede conclusão quando a regra SQL se aplica.
- Ciclos em dependências de tarefas e de portfólio são recusados.
- Limites WIP são configurados no projeto e verificados nas operações do quadro.
- O status é movido por função atômica, preservando a ordenação da coluna e o histórico.

## 6. Operação diária por papel

### Executor

1. Abra **Início** e resolva primeiro a seção “Precisa da minha atenção”.
2. As atividades atribuídas aparecem diretamente em Meu trabalho; observe os vínculos entre projetos pendentes.
3. Abra a tarefa para consultar critérios, checklist, prazo, atividade e anexos.
4. Registre horas na própria tarefa. Use descrição útil para que a aprovação e a fatura sejam auditáveis.
5. Se não puder continuar, marque o bloqueio com motivo ou use **Devolver com dúvida**.
6. Ao concluir, envie para a próxima etapa ou conclua a atribuição. Acompanhe o retorno em “Aguardando terceiros”.

### Gestor de projeto

1. Crie ou atualize o projeto, as datas, orçamento e saúde.
2. Configure colunas e limites WIP em **Operações do projeto**.
3. Crie/importe demandas, defina responsável, datas, estimativas e dependências.
4. Acompanhe capacidade, atrasos e bloqueios no **Painel de gestão**. Clique no colaborador para ver suas tarefas.
5. Quando precisar comparar o plano aprovado com o atual, capture um plano de referência em **Planejamento avançado**.
6. Use ações em massa para alterar responsável, status, prazo ou prioridade de várias tarefas.

### Gestão financeira

1. Cadastre cliente e contrato, incluindo tipo, período, valor/hora, orçamento e franquia de minutos.
2. Revise os apontamentos pendentes. A aprovação congela a elegibilidade para faturamento; horas faturadas não devem ser alteradas.
3. Gere a fatura para cliente e período somente com horas aprovadas e não faturadas.
4. Atualize o ciclo da fatura: `draft`, `issued`, `paid` ou `cancelled`.
5. Consulte Indicadores e Painel Executivo para custo, receita faturada e margem.

## 7. Painel de gestão e planejamento corporativo

O **Painel de gestão** abre na ocupação mensal. Escolha o mês, o projeto e, se for administrador, a equipe. Clique no nome para comparar semanas ou no percentual para abrir os dias da semana e as atividades correspondentes. **Expandir relatório** amplia gráfico e tabelas. **Esc** restaura a visualização. O planejado usa as estimativas atuais de tarefas-folha ativas no cadastro, inclusive concluídas, distribuídas pelas datas programadas. O apontado usa as horas registradas pela pessoa e a data do lançamento. A capacidade considera jornada, feriados e ausências aprovadas. Ao filtrar um projeto, a capacidade continua sendo a disponibilidade total da pessoa. **Painel semanal e entregas** abre a visão operacional da semana atual. Use os filtros de período e projeto e, para administradores, de equipe. Os cartões mostram sobrecarga, atrasos, bloqueios e entregas no prazo. O cálculo de entregas no prazo considera tarefas com prazo concluídas no período.

Na visão operacional semanal, ao clicar em uma pessoa, o painel mostra suas tarefas atribuídas e não arquivadas, agrupadas por projeto e sem o recorte aplicado no painel. As tarefas abrem diretamente no projeto de origem. O ajuste de capacidade semanal fica no detalhe do colaborador.

O link **Planejamento avançado** dá acesso às ferramentas de uso eventual.

| Recurso | Como funciona |
|---|---|
| Capacidade | A agenda de trabalho mantém capacidade semanal por pessoa/equipe. Feriados e ausências reduzem a capacidade efetiva. |
| Riscos | Mostra atrasos, bloqueios, sobrecarga e itens de atenção para priorização. |
| Baseline | Captura uma fotografia de datas, orçamento e tarefas do projeto; a baseline ativa serve como referência de desvio. |
| Dependências de portfólio | Vincula projetos/tarefas de projetos distintos com tipo e defasagem em dias, sem permitir ciclos. |
| Modelos | Armazena definição reutilizável de tarefa, com escopo opcional de projeto/equipe. |
| Recorrências | Guarda regra diária, semanal ou mensal, intervalo, fuso, próxima execução, prazo relativo, responsável e limite de ocorrências. Pode ser pausada ou atualizada. |

As regras de recorrência são persistidas no banco e executadas pelo job privado `pulseboard-recurring-tasks` a cada 15 minutos quando a extensão `pg_cron` está disponível no Supabase. A geração é idempotente: cada ocorrência possui uma chave única, respeita fuso, etapa configurada, data final e limite de ocorrências. Antes de ativar recorrências em produção, a operação deve confirmar que esse job está agendado e concluindo com êxito; a aplicação web não deve executar um segundo agendador.

Em **Projetos → Cronograma → Linha do tempo**, consulte a linha do tempo por projeto, responsável e situação. Alterne entre **Semana**, **Mês** e **Trimestre** e use **Hoje** para voltar à data atual. Expanda ou recolha um projeto na grade lateral. Clique no título ou na barra de uma tarefa para abri-la no quadro. Expanda **Caminho crítico e vínculos** para consultar dependências entre projetos e destacar ou filtrar o caminho crítico. O cálculo usa a duração estimada e as dependências entre tarefas do projeto.

## 8. Comunicação, anexos e notificações

### Conversa da tarefa

Na aba **Conversa e execução**, clique em **Responder** na própria mensagem. O formulário mostra para quem você está respondendo, e a resposta publicada exibe a referência à mensagem original. Use **Cancelar resposta** para enviar uma mensagem independente ou **Avisar pessoas** para selecionar os destinatários do aviso.

Na lista de **Subtarefas**, use **Arquivar subtarefa** ou **Excluir subtarefa definitivamente**. Com operações compartilhadas habilitadas, qualquer usuário ativo pode criar, arquivar, restaurar, excluir e mudar a etapa de tarefas de outras pessoas e equipes. A exclusão de uma tarefa exige arquivamento e respeita os bloqueios de horas, subtarefas e dependências ativas. Se houver horas, a tarefa pode permanecer arquivada. Se outra atividade ativa depender dela, o sistema pode impedir o próprio arquivamento. A mensagem na tela informa o motivo.

O **Checklist de conclusão** reúne a inclusão e a marcação de itens e mostra o total concluído. A marcação muda após a confirmação do sistema. Para lançar horas, criar uma subtarefa ou enviar um arquivo, abra o formulário na seção correspondente. Os registros já existentes continuam visíveis.

Comentários aceitam texto, resposta a uma mensagem, tipo “pergunta” e menções. O texto é limitado a 5.000 caracteres. O autor pode editar ou excluir logicamente seu comentário; a exclusão deixa um registro (“Mensagem excluída”) e remove os anexos associados.

Imagens aceitas no chat: JPEG, PNG, WebP e GIF, até quatro por mensagem, com 8 MB por imagem e 20 MB no total. Arquivos gerais da tarefa aceitam até 25 MB e podem apontar para uma versão anterior. O conteúdo fica em bucket privado e é servido pelo controlador apenas após o acesso à tarefa ser validado pelo Supabase.

### Notificações

Notificações são individuais e possuem tipo, prioridade, destino, status de leitura e chave de deduplicação. Elas são criadas para eventos como atribuição, comentário, menção, prazo e andamento de fluxo. O ícone no topo consulta `/Notifications/List`; a conexão SSE em `/Notifications/Stream` avisa mudança na contagem de não lidas. Ao abrir o painel, o sistema marca as notificações como lidas.

As preferências de notificação são pessoais e ficam em `notification_preferences`. Os lembretes de vencimento são avisos no aplicativo para o executor e o responsável ativos que habilitaram essa preferência. **Prazo próximo** cobre as próximas 24 horas e **Tarefa atrasada** indica vencimento passado. Cada pessoa recebe no máximo um aviso de cada tipo por tarefa e dia em Brasília.

Os avisos de orçamento consideram o custo registrado nos apontamentos e são enviados ao proprietário do projeto conforme suas preferências, uma vez por faixa de dez pontos percentuais de consumo.

## 9. Automações e controles de quadro

Automações são específicas de um projeto. Uma regra ativa pode reagir a uma mudança de etapa, prioridade ou responsável. As ações incluem mover a tarefa, mudar a prioridade, definir o prazo, atribuir uma pessoa ou notificar o proprietário do projeto. A alteração original e seus efeitos são gravados juntos.

As ferramentas avançadas de **Operações do projeto** incluem:

- configuração de colunas, cor e limite WIP;
- ações em massa sobre tarefas;
- espelhamento de campos entre tarefas;
- dependências entre projetos;
- importação CSV/XLSX com prévia e mapeamento de colunas.

Para importação, o arquivo deve ser `.csv` ou `.xlsx`, ter no máximo 10 MB e passar pela tela de prévia. O envio de payload de confirmação é limitado a 2 MB.

## 10. Modelo de dados

As entidades abaixo são as principais. O esquema completo, gatilhos e políticas estão em `Database/`.

| Grupo | Tabelas |
|---|---|
| Identidade e organização | `profiles`, `teams`, `user_rates`, `clients`, `work_schedules`, `company_holidays`, `user_absences` |
| Projetos e tarefas | `boards`, `tasks`, `task_collaborators`, `task_checklists`, `task_dependencies`, `task_followers`, `task_field_history`, `task_field_mirrors` |
| Execução e comunicação | `task_assignments`, `task_comments`, `task_comment_attachments`, `task_mentions`, `task_files`, `activity_log`, `notifications`, `notification_preferences` |
| Governança | `task_approval_steps`, `approval_delegations`, `automations` |
| Planejamento | `project_baselines`, `portfolio_dependencies`, `task_templates`, `recurring_task_rules` |
| Financeiro | `time_logs`, `client_contracts`, `billing_invoices`, `billing_invoice_items` |

Funções SQL relevantes: `create_task_atomic`, `update_task_atomic`, `move_task_atomic`, `archive_task`, `restore_task`, `handoff_task`, `respond_task_assignment`, `review_task`, `decide_task_approval`, `bulk_manage_tasks`, `capture_project_baseline`, `add_portfolio_dependency`, `generate_billing_invoice` e `search_workspace`.

Gatilhos registram mudanças de status e conversa, recalculam as horas da tarefa, criam alertas de atribuição/comentário/menção, preservam snapshots de valores de horas e aplicam automações. Por isso, integrações externas devem preferir as funções RPC e o modelo oficial, em vez de atualizar tabelas críticas diretamente.

## 11. Segurança

- Toda ação POST recebe validação antiforgery automática.
- O login é feito no Supabase e a aplicação cria um cookie de autenticação ASP.NET; a sessão expira em oito horas com renovação deslizante.
- O token de acesso do usuário é mantido somente no ticket criptografado do cookie e usado para criar o cliente Supabase com seu contexto RLS.
- A `ServiceRoleKey` é usada só no servidor para administração e Storage privado. Nunca pode ir ao navegador ou ao Git.
- Políticas RLS controlam o acesso a quadros, tarefas e registros relacionados. A página Projetos disponibiliza o resumo de todos os projetos a perfis ativos.
- Perfis desativados são impedidos de operar e o campo de função possui proteção adicional no banco.
- Comentários apagados são exclusão lógica para manter trilha de auditoria; projetos e tarefas são arquivados/restaurados em vez de removidos definitivamente.

## 12. Instalação e configuração

### Pré-requisitos

- SDK .NET compatível com `net7.0` e runtime ASP.NET Core 7;
- projeto Supabase;
- acesso ao SQL Editor do Supabase;
- Node.js **não** é necessário para executar a aplicação.

### Segredos locais

No diretório do projeto, configure User Secrets ou variáveis de ambiente:

```powershell
dotnet user-secrets init
dotnet user-secrets set "Supabase:Url" "https://SEU-PROJETO.supabase.co"
dotnet user-secrets set "Supabase:AnonKey" "SUA_CHAVE_PUBLICA"
dotnet user-secrets set "Supabase:ServiceRoleKey" "SUA_CHAVE_DE_SERVICO"
```

Consulte a sequência histórica em [Database/README.md](Database/README.md) e confira as dependências das migrações versionadas do piloto no [mapa de banco de dados](.codex/banco.md).

Depois execute:

```powershell
dotnet restore
dotnet run
```

O endpoint de saúde é `GET /health`.

### Deploy no Render

O repositório traz `Dockerfile` e `render.yaml`. Configure `Supabase__Url`, `Supabase__AnonKey` e `Supabase__ServiceRoleKey` no serviço. Em produção, a proteção de dados persiste as chaves em `App_Data/keys`; num ambiente com disco persistente, configure `DataProtection__KeysPath` para esse volume. Sem disco persistente, reinícios podem invalidar cookies existentes.

## 13. Estrutura do código

O [mapa técnico](.codex/README.md) detalha ações dos controllers, serviços, models, regras, integrações e validação.

| Caminho | Conteúdo |
|---|---|
| `Program.cs` | Registro de serviços, cookies, políticas, proteção de dados, middlewares, rota e health check. |
| `Controllers/` | Endpoints MVC por módulo e validação de entrada/orientação de resposta. |
| `Services/` | Casos de uso e acesso ao Supabase: projetos, trabalho, planejamento, faturamento, relatórios, organização e operações de quadro. |
| `Models/` | Modelos PostgREST e view models. |
| `Domain/WorkRules.cs` | Cálculos puros de capacidade, utilização, precisão, faturamento e caminho crítico. |
| `Security/` | Constantes das políticas de autorização. |
| `Views/` | Telas Razor e componentes compartilhados. |
| `wwwroot/js/` | Interações de quadro, Gantt e operações avançadas. |
| `Database/` | Esquema base, upgrades idempotentes, RLS, funções e gatilhos. |
| `PulseBoardMigration.Tests/` | Testes das regras de domínio e view model de Meu trabalho. |

## 14. Rotina de suporte e manutenção

1. **Antes de atualizar**: faça backup do Supabase, avalie o script de upgrade e teste em ambiente de homologação.
2. **Banco**: aplique scripts como migrações; não cole trechos isolados sem transação e validação. O esquema principal é idempotente, mas upgrades têm ordem definida em `Database/README.md`.
3. **Após atualizar**: valide login, acesso RLS de usuário comum, criação/atribuição, handoff, dependências, checklist, arquivamento, conversa/anexos e faturamento.
4. **Observabilidade**: logs da aplicação vão para console e debug. Investigue erros de RPC/PostgREST e as mensagens de validação retornadas nas telas.
5. **Custo e dados**: revise contratos antes de aprovar horas; snapshots de custo/venda em `time_logs` preservam o histórico mesmo quando a taxa atual muda.

Os testes automatizados atuais são executados com:

```powershell
dotnet test PulseBoardMigration.Tests/PulseBoardMigration.Tests.csproj --no-restore
```

Na verificação deste manual, os 14 testes foram aprovados.

## 15. Checklist de início de operação

1. Criar usuários e atribuir papel, equipe e custo/hora.
2. Cadastrar clientes e contratos, quando houver cobrança.
3. Configurar capacidade semanal, feriados e ausências.
4. Criar projeto, período planejado, orçamento, saúde e colunas.
5. Configurar WIP, automações e dependências necessárias.
6. Criar/importar tarefas com responsáveis, estimativas, prazo e critérios de aceite.
7. Orientar executores a trabalhar por **Meu trabalho**, registrar horas e concluir handoffs.
8. Monitorar riscos/capacidade, aprovar horas e gerar faturas por período.

## Grade geral de atividades

Abra Atividades e escolha Geral, Minhas atividades ou uma equipe. Digite o título na linha da competência e pressione Enter. O destino padrão é o quadro Atividades gerais do criador. Para trabalhar em um escopo específico, escolha o quadro antes de cadastrar. A linha herda o mês e a equipe da aba. Minhas atividades atribui a tarefa a você. Clique nas células para alterar responsável, equipe, cliente, tipo de projeto, etapa ou datas. A coluna Projeto classifica o trabalho. O link Quadro abre o projeto de origem. Uma alteração concorrente exige atualizar a página.

Ao lado do título, clique em **Detalhes**. A atividade abre em outra aba, diretamente em **Conversa e execução**, onde você pode ler e adicionar comentários. Use **Resumo** para consultar os dados da atividade. Feche a aba para voltar à mesma posição na grade.

A grade abre no mês atual de São Paulo. Escolha ano e mês e clique em **Aplicar**. As setas atravessam a virada do ano e **Hoje** retorna ao mês atual. As abas preservam o período. **Todos os meses** mostra os 12 meses do ano recolhidos, inclusive os vazios para planejamento. **Sem competência** reúne tarefas sem mês, independentemente do ano. A linha de cadastro herda o mês do grupo aberto.

Em **Painel de gestão → Calendário de atividades**, filtre por equipe e pessoa e navegue com as setas ou **Hoje**. As atividades aparecem entre o início e o fim planejados. Clique na atividade para abrir seus detalhes. Use **Sem data** para localizar atividades sem início e fim.

No menu **Projetos → Cronograma**, a aba **Calendário** abre primeiro. Selecione **Linha do tempo** para o Gantt e clique em **Calendário** para retornar. Os links existentes para /Schedule continuam abrindo a linha do tempo.

A linha do tempo abre no mês atual, com dias no cabeçalho e projetos recolhidos. O número ao lado do projeto informa quantas atividades correspondem aos filtros. Abra um projeto para ver responsável, prazo e barra. Use Semana, Mês ou Trimestre para aproximar ou afastar a escala. **Ajustar ao período** escolhe uma escala conforme a duração das atividades filtradas e rola até a primeira delas. Ao apontar para a barra, consulte o título completo, responsável, prazo e situação.

### Desenvolvimento e teste

Em **Fluxo e dependências → Enviar para a próxima etapa**, o executor seleciona a coluna de Teste ou Homologação e outra pessoa como executora. Marque **Enviar para teste e bloquear avanço até o resultado** e informe as instruções. A rodada usa o prazo e o esforço atuais. Enquanto estiver aberta, a etapa e o responsável ficam protegidos.

Em **Meu trabalho**, a pessoa indicada recebe a rodada diretamente. Se encontrar um problema, descreve as correções e clica em **Devolver para desenvolvimento**. Quando o teste estiver OK, pode registrar uma observação e clicar em **Teste OK e devolver**. Nos dois casos, a atividade volta aberta à pessoa que enviou, na coluna de origem, e o resultado fica na conversa e no histórico. Após corrigir, o responsável pode enviar uma nova rodada; quando terminar o trabalho, pode concluir a atividade. Dependências e checklist são verificados na conclusão da atividade.

O responsável também encontra essas ações em **Detalhes da demanda**, no topo da janela. Para uma etapa comum, aparece **Concluir e devolver** ou **Concluir atividade**, conforme o caso. Durante o teste, aparecem as opções de registrar OK ou devolver para correção.

Ao mover uma atividade no Kanban, vínculos pendentes com outros projetos podem impedir a conclusão; o cartão retorna à coluna anterior e uma mensagem explica o bloqueio.

Em **Meu trabalho → Acompanhando**, atividades enviadas para teste aparecem com fundo violeta, a indicação **Aguardando teste** e o nome da pessoa responsável. Clique no cartão para abrir a atividade.

O cadastro de pré-requisitos entre atividades do mesmo projeto foi removido. Vínculos antigos foram desativados e preservados em histórico protegido. Vínculos entre projetos continuam disponíveis em Operações do projeto.

Na aba **Tabela** de um quadro, edite diretamente atividade, responsável, equipe, cliente, classificação de projeto, status e datas. A alteração é salva ao sair da célula ou selecionar uma opção; os campos ficam desabilitados quando você não tem permissão para editar a atividade. Horas e SLA continuam disponíveis para consulta. Use **Detalhes** para abrir a demanda e **Nova demanda** para cadastrar outra. Os filtros de ciclo e pessoa continuam disponíveis.

Ao abrir o quadro, o ciclo atual e seu nome já vêm selecionados. O filtro de pessoa inclui as atividades atribuídas a você e aquelas em que você colabora. Você pode trocar a pessoa, escolher **Toda a equipe** ou mudar o ciclo. Ao recarregar a página, os filtros escolhidos são mantidos.

Na grade geral e na Tabela do quadro, **Início** e **Fim** são datas no fuso de Brasília. Para remover uma data, limpe o campo e saia da célula. Se o fim for anterior ao início ou se outra pessoa já tiver alterado a atividade, a tela exibe a mensagem e restaura o valor anterior da célula.

Na versão local, ao classificar uma atividade como **Suporte**, a grade mostra o campo **SLA (min)** para definir o tempo de atendimento em minutos úteis. A mesma opção está em **Detalhes → Resumo e planejamento → Atendimento e exceções**. O prazo conta das 9h às 18h, em Brasília, excluindo fins de semana e feriados aplicáveis. Avisos são verificados a cada 15 minutos e usam os 60 minutos úteis antes e depois do vencimento; alterar o SLA inicia uma nova rodada de alertas. Prazos anteriores são preservados mesmo que a classificação seja alterada. A disponibilidade depende da instalação da migração e da publicação desta versão.

No cadastro e na edição de uma demanda, use o campo Projeto para selecionar a classificação apresentada nas grades. A opção em branco deixa a demanda sem classificação. Ao escolher Suporte, o campo de SLA em minutos úteis fica disponível na edição.

Ao salvar uma edição com sucesso, você volta ao quadro na mesma visualização e com os filtros selecionados. Se a edição falhar, o modal permanece aberto com a mensagem e os valores que você preencheu.
