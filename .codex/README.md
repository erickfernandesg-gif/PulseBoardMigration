# Mapa técnico do PulseBoard

O PulseBoard organiza projetos, tarefas, pessoas, capacidade e faturamento. A aplicação ASP.NET Core MVC monta as telas e orquestra ações. O Supabase fornece autenticação, PostgreSQL via PostgREST e armazenamento privado. O banco aplica permissões por linha e concentra as transições críticas.

| Para trabalhar em | Consulte |
|---|---|
| Ações MVC, rotas, serviços, models e interface | [Catálogo de componentes](componentes.md) |
| Sessão, quadros, handoff, aprovações, planejamento e faturamento | [Fluxos e regras](fluxos.md) |
| Supabase, RLS, armazenamento, RPCs e migrações | [Banco de dados](banco.md) |
| Configuração local, testes, deploy e atualização deste mapa | [Operação e validação](operacao.md) |
| Operação pela perspectiva do usuário | [Manual do sistema](../MANUAL_DO_SISTEMA.md) |
| Estado verificado do checkout, Render e banco hospedado | [Auditoria técnica](auditoria.md) |

Comece em `Program.cs` para DI, middleware, políticas e rota padrão. Para um comportamento específico, parta do controller indicado no catálogo e confira as regras de persistência em SQL. Os arquivos descrevem o que está versionado neste checkout. O estado de um ambiente Supabase ou Render deve ser verificado no ambiente correspondente.
