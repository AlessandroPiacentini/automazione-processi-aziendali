# Workforce.HookRelay

Piccolo programma che Claude Code esegue prima di ogni uso di uno strumento. Inoltra la richiesta al control plane e riporta la risposta.

- Accetta solo «nessuna obiezione» o un divieto. Qualsiasi altra cosa blocca.
- Ogni errore termina con codice 2, che per Claude Code significa «non eseguire».
- Le scadenze sono a scalare: relay 6 secondi, comando 9, hook 15. Un blocco arriva sempre prima che l'hook scada, perché un hook scaduto lascerebbe passare lo strumento.
- Usa `http` solo verso la macchina locale o la rete Tailscale.

Codice in [Relay.cs](Relay.cs). Motivazioni in [ADR-009](../../docs/workforce/adr/ADR-009-enforcement-hook-e-configurazione-gestita.md).
