# ADR-005 — Regole imposte dal codice (PolicyEngine + hook), non dall'LLM

**Stato:** Accettato · **Data:** 16/11/2026

## Contesto
Gli LLM sono vulnerabili a prompt injection e possono non seguire le istruzioni. Il sistema gestisce azioni con effetti reali (messaggi a persone, codice dei clienti, calendario).

## Decisione
Tutte le regole di sicurezza, gerarchia, approvazione, budget e DoD sono valutate dal PolicyEngine .NET, applicate (a) dal Bus su ogni messaggio e (b) dagli hook `PreToolUse` su ogni tool call. Identità (`from`), `tenant` e `trust` sono impostati dal sistema, mai dall'agente. Le istruzioni nel `CLAUDE.md` sono solo difesa in profondità.

## Conseguenze
- Ogni nuova capability va registrata nel catalogo permessi.
- Test obbligatori sui casi di negazione.
