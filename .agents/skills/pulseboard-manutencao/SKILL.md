---
name: pulseboard-manutencao
description: Investigar e manter o PulseBoard ao corrigir bugs, alterar módulos MVC, revisar fluxos de trabalho ou mudar regras no Supabase. Inclui atualizar o mapa técnico da área alterada no mesmo conjunto de mudanças.
---

# Manutenção do PulseBoard

Abra [o índice técnico](../../../.codex/README.md) e consulte a área envolvida. Use buscadores locais para encontrar a action MVC, seus consumidores em Razor/JS, a implementação no serviço e a definição SQL mais recente de cada regra afetada.

- Quadros e Meu trabalho compartilham a tarefa. Confira se uma alteração de coluna, atribuição ou aceite preserva tanto a visualização do quadro quanto as filas e alertas do usuário.
- Ações de tela passam por antiforgery. Verifique as regras de acesso da action e da sessão do usuário, inclusive RLS e escopo do registro para RPCs, download e operações de gestão.
- Quando o banco controla uma transição, preserve a chamada transacional existente. Confira o comportamento em tentativas repetidas ou concorrentes quando houver `row_version`, handoff, recorrência ou faturamento.
- Verifique a mudança pela entrada normal do módulo e aplique o procedimento de documentação de [AGENTS.md](../../../AGENTS.md). Use [operação e validação](../../../.codex/operacao.md) para escolher as verificações.
