# tests

15 progetti di test (xUnit) più `FakeCalendar`, un finto server calendario usato dalle prove complete.

```powershell
dotnet test GECO.Omni.Workforce.slnx --filter "Category!=Integration"
```

1.121 test. I test con dati a tabella contano un caso per riga, quindi il numero è più alto di quello dei metodi.

| Progetto | Cosa verifica |
|---|---|
| Domain | Capacità richieste, permessi, oscuramento dei segreti, percorsi, orari |
| Registry | Manifest, regole dell'organigramma, assunzioni, reparti; decine di comandi di shell ammessi e vietati |
| Policy | Decisioni su strumenti e messaggi, compresi i casi di errore |
| Provisioning | File generati per ogni agente e worktree git |
| Storage.Sqlite | Coda, approvazioni monouso, budget |
| Audit.Sqlite | Catena di hash, manomissioni rilevate, segreti oscurati |
| Runtime.ClaudeCode | Argomenti di avvio, lettura dello stream, risposta dell'hook |
| HookRelay | Blocco in caso di errore o di indirizzo non ammesso |
| Mcp.Bus | Inoltro degli strumenti e token |
| Gateway.Telegram | Lettura dei messaggi, pulsanti, mittenti ignorati |
| Scheduling | Scelta del nodo, code, accensione via rete |
| NodeAgent, NodeHost | Comportamento del nodo ed esecuzione dei comandi |
| Orchestration | Router, runner, assunzioni, sviluppo, quarantena, vendite, miglioramento |
| ControlPlane | Il sistema composto: richiesta, approvazione, azione, registro, nodi via HTTP |

## Test esclusi (`Category=Integration`)

Sono esclusi dal conteggio. Usano programmi veri e quelli con Claude Code consumano token:

- con Claude Code: `RealClaudeEndToEndTests`, `RealDevAgentEndToEndTests`, `RealRemoteDevAgentEndToEndTests`, `RealImprovementTests`, `RealQuarantineTests`, `ClaudeCodeEndToEndTests` e un test di `InstructionsDeliveryTests`;
- con ffmpeg e Whisper: `RealVoiceTests` (solo Windows, scarica il modello la prima volta).

`GECO_CLAUDE_PATH` indica il percorso di `claude`, se non è nel PATH.

Token, numeri di telefono, nomi e indirizzi nei test sono inventati.
