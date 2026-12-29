# Workforce.Storage.Sqlite

Lo stato del sistema su SQLite.

- [SqliteAgentBus.cs](SqliteAgentBus.cs): coda dei messaggi che sopravvive ai riavvii; un messaggio con lo stesso id non entra due volte.
- [SqliteApprovalStore.cs](SqliteApprovalStore.cs): approvazioni monouso. Il consumo è un aggiornamento condizionato in transazione, quindi due richieste contemporanee non possono usare la stessa.
- [SqliteBudgetLedger.cs](SqliteBudgetLedger.cs): token usati per agente e per giorno.
- [SqliteTaskStore.cs](SqliteTaskStore.cs), [SqliteWorkItemStore.cs](SqliteWorkItemStore.cs): compiti e lavori di sviluppo.
- [SqliteReferenceStore.cs](SqliteReferenceStore.cs): collega un riferimento opaco al contatto reale, che l'agente non vede.
- [SqliteThreadSessions.cs](SqliteThreadSessions.cs), [SqliteChannelMessageMap.cs](SqliteChannelMessageMap.cs): sessioni da riprendere e messaggi Telegram a cui si può rispondere.
