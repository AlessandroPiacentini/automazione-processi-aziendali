# Tools

Sei strumenti che un agente LLM può chiamare durante un'istruttoria CQS:

| Strumento | Compito |
|---|---|
| `EstraiDocumentoTool` | estrae i campi di un documento |
| `VerificaCompletezzaTool` | elenca i documenti mancanti |
| `CalcolaQuotaCedibileTool` | calcola la rata massima |
| `ValutaCoerenzaTool` | chiede al giudice LLM se i documenti sono coerenti |
| `ScreeningAmlTool` | screening antiriciclaggio |
| `GeneraFascicoloTool` | prepara il fascicolo finale |

Appartengono alla prima versione, in cui l'agente decideva l'ordine dei passi. Oggi nessuna delle due applicazioni li registra (`AddCqsTools()` non viene chiamato): l'ordine è fissato dal codice. Restano compilati e coperti da test.
