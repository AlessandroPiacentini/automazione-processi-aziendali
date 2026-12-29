# GECO.CRM.Worker

Processo in background, senza interfaccia. Registra sei lavori periodici in [Program.cs](Program.cs).

| Lavoro | Frequenza | Cosa fa |
|---|---|---|
| [OutboundMailWorker](Mailing/OutboundMailWorker.cs) | 5 minuti | Svuota la coda rispettando i controlli, poi cerca anomalie |
| [InboundMailWorker](Mailing/InboundMailWorker.cs) | 5 minuti | Legge la casella in sola lettura; registra bounce e risposte |
| [SequenceEngineWorker](Sequences/SequenceEngineWorker.cs) | 30 minuti | Prepara i passi di sequenza in scadenza |
| [PredictionResolverWorker](Predictions/PredictionResolverWorker.cs) | 6 ore | Confronta le previsioni con i risultati |
| [StuckRunWorker](Health/StuckRunWorker.cs) | 1 ora | Chiude le esecuzioni dell'agente ferme da oltre 2 ore |
| [DomainEmailPatternWorker](EmailPatterns/DomainEmailPatternWorker.cs) | 7 giorni | Impara la forma degli indirizzi per dominio |

[BounceParser](Mailing/BounceParser.cs) legge le notifiche di mancata consegna nel formato standard (RFC 3464).

## Configurazione

Sezione `Outreach` di [appsettings.json](appsettings.json); valori predefiniti e altre soglie in [EmailOptions.cs](Mailing/EmailOptions.cs).

- `Outreach:Worker:DryRun`: `true` nel file fornito. Se la chiave manca, il valore del codice è `false`, cioè **invio reale**: non toglierla.
- `Outreach__Email__Smtp__Password` e `Outreach__Email__Imap__Password`: solo variabili d'ambiente.
- `CRM_SENDING_DISABLED=true`: ferma tutti gli invii senza passare dal database.
- `ConnectionStrings__CrmDb`: lo stesso file del portale.
