# ADR-006 — API prima del browser; lock del browser per nodo

**Stato:** Accettato · **Data:** 16/11/2026

**Aggiornamento:** è realizzato il lock del browser. Le API dei social e il browser come ripiego non sono collegati.

## Contesto
Chrome via Claude Code usa la sessione reale dell'utente, è costoso in token (screenshot) e conteso tra agenti. L'automazione via browser di social e WhatsApp espone a restrizioni degli account.

## Decisione
- API ufficiali come prima scelta (social, WhatsApp Business, CRM via MCP).
- Browser solo come fallback, con allowlist di domini per agente e lettura testuale preferita agli screenshot.
- Lock con lease sul browser per nodo/profilo (`sessioni_browser_parallele`).

## Conseguenze
- Collector e adapter API da sviluppare; meno token e meno rischio sugli account.
