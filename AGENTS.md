# PulseBoard — instruções do repositório

Ao iniciar qualquer solicitação neste repositório, leia este `AGENTS.md` antes de executar outras ações e siga suas instruções durante toda a tarefa. Em seguida, consulte o índice técnico e os documentos pertinentes conforme a seção abaixo.

O PulseBoard é uma aplicação ASP.NET Core MVC com Razor, JavaScript e Supabase. A entrada `/` direciona usuários autenticados para a grade geral em `/Activities`. O código, os projetos .NET e as definições SQL determinam o comportamento atual.

## Ao iniciar uma tarefa

1. Leia [o índice técnico](.codex/README.md) e os documentos da área afetada.
2. Confirme o fluxo no código. Siga a action do controller até o serviço, a view/JavaScript, o model e as tabelas/RPCs aplicáveis. Para dados, confira a ordem em [Database/README.md](Database/README.md) e as revisões em `supabase/migrations/`.
3. Preserve os contratos existentes de sessão, antiforgery, RLS e escopo de projeto/equipe. Se a alteração envolver estado operacional ou financeiro, confira as regras transacionais no banco.

## Ao concluir uma alteração

- Atualize, no mesmo conjunto de mudanças, as seções de `.codex/` afetadas por alterações de código, SQL, interface, infraestrutura ou procedimento. Revise o catálogo também ao criar, mover ou remover arquivos mapeados.
- Quando mudar algo que o usuário vê ou faz, atualize também o [manual funcional](MANUAL_DO_SISTEMA.md). Quando mudar a instalação, o deploy ou o banco, revise os guias de operação correspondentes.
- Registre na documentação o comportamento que ficou vigente, incluindo regras, limites e caminhos. Se a revisão confirmar que o mapa segue correto, informe isso na entrega.
- Execute a validação proporcional ao que mudou e informe o que foi verificado. Para testes .NET sem ambiente externo, use `dotnet test PulseBoardMigration.sln --filter "FullyQualifiedName!~LivePilotSmokeTests"`.

A habilidade de projeto [pulseboard-manutencao](.agents/skills/pulseboard-manutencao/SKILL.md) orienta essa rotina. Ela também pode ser invocada com `$pulseboard-manutencao`.
