# ADR-003 — Modalità `task` (default) e `resident` (opzionale via Channels)

**Stato:** Accettato — modo `task` confermato dalle prove, `resident` rinviato · **Data:** 16/11/2026

## Contesto
Channels (research preview) permette di spingere messaggi in una sessione interattiva in esecuzione. Le sessioni lunghe accumulano contesto (costo per turno crescente) e la feature è in preview.

## Decisione
- Default: modo `task` — una sessione per task/thread, chiusa a fine lavoro, ripresa con `--resume` nello stesso thread.
- Opzionale: modo `resident` con channel custom `geco-bus`, solo per agenti che ne traggono beneficio dimostrato nelle prove preliminari.

## Conseguenze
- Minor consumo e minor dipendenza da feature in preview.
- Il Bus deve poter riattivare un agente (nuova sessione o resume) quando arriva una risposta/approvazione.

## Esito delle prove preliminari (17/11/2026)
- `task`: verificato end-to-end (sessione assegnata, ripresa con `--resume`, contesto mantenuto).
- `resident` via Channels: **non praticabile oggi** per agenti non presidiati. Il flag per un channel custom è ignorato con `-p` e chiede una conferma a schermo; il server deve stare in un `.mcp.json`, in conflitto con `--strict-mcp-config`; non è documentato il funzionamento su Windows. Decisione: non si usa; da rivalutare quando Channels esce dalla preview.
