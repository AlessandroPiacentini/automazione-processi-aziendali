# ADR — Decisioni di architettura

Ogni ADR (*Architecture Decision Record*) riporta una decisione alla sua data: contesto, scelta, alternative, conseguenze. Se è stata superata, lo dice una nota di aggiornamento. Le «fasi» citate sono le tappe dello sviluppo.

| ADR | Titolo | Stato |
|---|---|---|
| [001](ADR-001-claude-code-come-runtime.md) | Claude Code come motore degli agenti | Accettato |
| [002](ADR-002-runner-dotnet-su-cli.md) | Runner .NET che avvia il CLI `claude` | Accettato |
| [003](ADR-003-modalita-task-e-resident.md) | Una sessione per compito; sessione sempre aperta rinviata | Accettato |
| [004](ADR-004-control-plane-su-vps.md) | Control plane centrale su server, nodi esecutori | Superato in parte da 010, 012 e 015 |
| [005](ADR-005-policy-imposta-dal-codice.md) | Regole imposte dal codice | Accettato |
| [006](ADR-006-api-prima-del-browser-e-lock.md) | API prima del browser; lock del browser | Accettato, realizzato in parte |
| [007](ADR-007-uso-personale-e-piano-b-api.md) | Uso personale; alternativa con API key | Accettato |
| [008](ADR-008-tenant-per-cliente.md) | Un tenant per cliente | Accettato, realizzato in parte |
| [009](ADR-009-enforcement-hook-e-configurazione-gestita.md) | Hook che blocca in caso di guasto, configurazione gestita, identità dalla sessione | Accettato |
| [010](ADR-010-host-unico-fase-1-e-api-del-bus.md) | Un solo processo; `geco-bus` con token di turno | Accettato |
| [011](ADR-011-connettori-dell-account-per-gli-agenti-che-li-dichiarano.md) | Connettori dell'account solo per chi li dichiara | Accettato |
| [012](ADR-012-protocollo-nodo-agent.md) | Protocollo dei nodi: HTTP con chiave per nodo | Accettato, limite di rete superato da 015 |
| [013](ADR-013-agenti-di-sviluppo-permessi-su-file-shell-e-git.md) | Agenti di sviluppo: permessi su file, shell e git | Accettato |
| [014](ADR-014-esecuzione-su-nodi-remoti.md) | Esecuzione su nodi remoti | Accettato, limite di rete superato da 015 |
| [015](ADR-015-rete-tailscale-istruzioni-degli-agenti-e-avvio-automatico.md) | Rete Tailscale, istruzioni da file gestito, avvio automatico | Accettato |
| [016](ADR-016-organizzazione-viva-assunzioni-e-report.md) | Assunzioni approvate dal CEO, riepiloghi dal codice | Accettato |
| [017](ADR-017-reparti-di-sviluppo-dod-e-merge-imposti-dal-codice.md) | Reparti di sviluppo: verifiche e merge imposti dal codice | Accettato |
| [018](ADR-018-quarantena-collector-e-azioni-in-uscita-imposte-dal-codice.md) | Quarantena e azioni in uscita imposte dal codice | Accettato, canali esterni non collegati |
| [019](ADR-019-self-improvement-propone-il-codice-misura-il-ceo-approva.md) | Miglioramento: il sistema propone, il CEO approva, il codice applica | Accettato |
