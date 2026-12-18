# PulseBoard

Aplicação ASP.NET Core MVC e Razor para gestão de projetos, atividades,
equipes e faturamento. O Supabase fornece autenticação, PostgreSQL e armazenamento.
Após o login, a entrada padrão é a grade de atividades em `/Activities`.

## Onde começar

| Caminho | O que procurar |
|---|---|
| [Program.cs](Program.cs) e [Security/](Security/) | Inicialização, autenticação, políticas de acesso, antiforgery e registro dos serviços. |
| [Controllers/](Controllers/) e [Services/](Services/) | Rotas MVC, leitura e gravação pelo Supabase, armazenamento e tarefas em segundo plano. |
| [Domain/](Domain/) e [Models/](Models/) | Regras de negócio, entidades do banco e dados de apresentação. |
| [Views/](Views/) e [wwwroot/](wwwroot/) | Telas Razor, componentes compartilhados, scripts, estilos e bibliotecas do navegador. |
| [Database/](Database/) e [supabase/migrations/](supabase/migrations/) | Esquema base, upgrades históricos, deltas versionados e testes de banco. |
| [PulseBoardMigration.Tests/](PulseBoardMigration.Tests/) | Testes de domínio, sessão, filtros e integrações. |

Antes de editar, leia [AGENTS.md](AGENTS.md) e o [mapa técnico](.codex/README.md).
O [manual funcional](MANUAL_DO_SISTEMA.md) descreve o uso por perfil. A
[auditoria técnica](.codex/auditoria.md) registra as diferenças verificadas entre
o código, o Render e o banco hospedado.

## Pré-requisitos

- SDK .NET compatível com `net7.0` e runtime ASP.NET Core 7
- Projeto Supabase
- Node.js é usado pelos testes SQL isolados. A aplicação web funciona sem uma etapa de build Node.js.

## Configuração

Crie `appsettings.Local.json` no diretório da aplicação. Preencha a URL do projeto,
a chave pública e a chave secreta da API do Supabase.

```json
{
  "Supabase": {
    "Url": "https://SEU-PROJETO.supabase.co",
    "AnonKey": "SUA-CHAVE-PUBLICA",
    "ServiceRoleKey": "SUA-CHAVE-SECRETA"
  }
}
```

O arquivo fica fora do Git, do contexto Docker e do pacote de publicação.
Em instalações que usam esse formato, coloque o arquivo no diretório de conteúdo
do servidor após publicar. O arquivo prevalece sobre User Secrets. Variáveis de
ambiente e argumentos de linha de comando continuam com prioridade maior.

`ServiceRoleKey` é usada apenas no servidor para operações privilegiadas,
incluindo administração e acesso aos buckets privados de imagens e arquivos das
tarefas. As consultas de metadados usam a sessão do usuário e RLS.

Para preparar o banco, confira a sequência histórica em [Database/README.md](Database/README.md)
e as dependências das migrações em [banco de dados](.codex/banco.md).

## Execução

```powershell
dotnet restore PulseBoardMigration.sln
dotnet run --project PulseBoardMigration.csproj
```

## Ambiente de teste no Render

O repositório inclui um `Dockerfile` e um Blueprint `render.yaml`. No Render,
crie um **Blueprint**, conecte este repositório e informe os três segredos que o
Blueprint solicitar:

- `Supabase__Url`
- `Supabase__AnonKey`
- `Supabase__ServiceRoleKey`

Os nomes usam `__` porque o ASP.NET Core converte essa notação para as chaves
`Supabase:Url`, `Supabase:AnonKey` e `Supabase:ServiceRoleKey`.

O serviço expõe `/health` para o health check do Render e escuta a porta `10000`
dentro do container. O plano gratuito hiberna quando fica sem tráfego e usa disco
efêmero; por isso, usuários autenticados precisarão entrar novamente depois de um
redeploy ou reinício.

Para conservar os cookies entre reinícios em um plano com disco persistente,
monte o disco (por exemplo, em `/var/data`) e configure também:

```text
DataProtection__KeysPath=/var/data/keys
```

Não exponha `Supabase__ServiceRoleKey` no navegador nem grave seu valor no Git.

## Validar alterações

```powershell
dotnet test PulseBoardMigration.sln --filter "FullyQualifiedName!~LivePilotSmokeTests"
```

O [guia de operação](.codex/operacao.md) traz os testes HTTP, SQL e por módulo.

## Atualização do banco

Compare a versão instalada com as migrações necessárias à alteração de código.
O esquema-base e os upgrades históricos ficam em `Database/`. Os deltas
versionados do piloto ficam em `supabase/migrations/` e podem depender de
definições específicas dos upgrades anteriores.
