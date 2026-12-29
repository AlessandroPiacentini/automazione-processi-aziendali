# ADR-001 — Claude Code come runtime degli agenti

**Stato:** Accettato · **Data:** 16/11/2026

## Contesto
Gli agenti devono poter essere svegliati da eventi esterni, comunicare tra loro, avere prompt, tool e permessi controllati. L'app Claude non può essere invocata da un programma esterno e non condivide contesto tra chat.

## Decisione
Usare **Claude Code** (binario ufficiale `claude`, login account Max) come runtime di tutti gli agenti. L'app Claude resta l'interfaccia personale del CEO.

## Conseguenze
- Vantaggio: Controllo completo di system prompt, MCP, hook, permessi, subagent.
- Vantaggio: Stessi modelli; connettori claude.ai e Chrome disponibili.
- Limite: Memoria, UI e artifact dell'app non disponibili agli agenti → memoria Omni, report via Telegram/documenti.
- Il comportamento "da ricerca" dell'app va replicato nei template `CLAUDE.md`.
