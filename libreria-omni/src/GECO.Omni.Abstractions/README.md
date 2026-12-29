# GECO.Omni.Abstractions

Contratti pubblici core dell'orchestrazione agentica GECO.Omni. Definisce le porte (interfacce) e i modelli condivisi su cui poggiano tutti gli altri pacchetti — Core, Providers, Tools, Blazor — senza esporre alcun dettaglio implementativo.

## Scopo

Questo progetto contiene **esclusivamente** interfacce, record ed enum: nessuna logica di business, nessun I/O, nessuna dipendenza NuGet (solo BCL e `System.Text.Json` incluso in `net10.0`). E' il cuore dell'architettura esagonale di GECO.Omni — definisce il contratto del provider LLM (`IAiResponsesClient`), del tool agente (`IAgentTool`), della strategia di approvazione (`IToolExecutionStrategy`), della persistenza dello stato (`IOrchestratorStateStore`, `IConversationStateStore`), del vault dei segreti (`ISecureVault`), del contesto per-tenant (`IAgenticContextProvider`) e dello streaming degli eventi agentici (`AgentEvent` e derivati). Ogni provider concreto e ogni adapter di tool ne dipende ma nessuno di questi finisce mai nel dominio: l'inversione delle dipendenze garantisce che la superficie API non possa mai trascinarsi dietro una breaking change da una libreria di terze parti. In ambito **IN scope**: contratti, DTO immutabili (record), eccezioni provider-agnostiche, gerarchie di eventi. **OUT of scope**: registrazione DI, parsing config, mapping verso SDK provider, qualunque logica.

## Utilizzo

Questo pacchetto non si registra direttamente — viene tirato in dipendenza da `GECO.Omni.Core` e dagli adapter dei provider/tool. L'host implementa le porte rilevanti e le registra prima di `AddGecoOmniCore()`:

```csharp
using GECO.Omni.Abstractions;

// Esempio: l'host fornisce un context provider per-tenant
services.AddScoped<IAgenticContextProvider, MyTenantContextProvider>();

// Esempio: l'host registra un vault desktop-only (DPAPI)
services.AddSingleton<ISecureVault, DpapiSecureVault>();

// Esempio: strategia di approvazione interattiva per WPF
services.AddScoped<IToolExecutionStrategy, WpfConfirmDialogStrategy>();

// Poi il Core puo' partire
services.AddGecoOmniCore();
```

Tutti i tipi vivono nel namespace `GECO.Omni.Abstractions`.

## Superficie pubblica principale

- `IAiResponsesClient` — porta del provider LLM: `OneShotAsync`, `CreateResponseAsync`, `ContinueResponseAsync`, `SubmitFunctionCallOutputsAsync` e relative varianti streaming.
- `IAgentTool` — singola capability invocabile: `ToolName`, `GetDefinition()` (schema JSON inviato al modello), `ExecuteAsync` con risultato `ToolDispatchResult` (mai lancia).
- `IAgentCapabilityContributor` — contribuisce descrizioni dei tool e sezione schema/contesto al system prompt; opzionalmente associato a tool specifici via `AssociatedToolNames`.
- `IToolExecutionStrategy` — gate di approvazione: `Approved` / `Denied` / `Suspend` (durable execution). L'enum `ToolApprovalDecision` codifica la decisione.
- `IOrchestratorStateStore` — persistenza `AgentStateSnapshot` per resume durevole tramite `resumeToken`.
- `IConversationStateStore` — cronologia messaggi per gli adapter che emulano la semantica `previousResponseId` (Anthropic, Ollama). L'adapter OpenAI **non** lo usa.
- `IRunHistoryReader` — lettore di `RunHistoryEntry` per fallback text-prepend quando lo snapshot in-memory e' andato perso.
- `IAgenticContextProvider` — risolve API key, modello di default, identita' utente (`AgenticUserContext`) e credenziali AWS/Google per scope tenant/utente.
- `ISecureVault` — storage cifrato dei segreti (DPAPI, Key Vault, Secrets Manager, in-memory per test).
- `IAiUsageSink` — sink fire-and-forget per tracking token/costi.
- `AiHttpException` — eccezione HTTP provider-agnostica.
- `AiModelCatalog` / `AiModelInfo` — schede dei modelli OpenAI (GPT-6, GPT-5.x, GPT-4.1/4o, serie o, embedding): stato e date di spegnimento con sostituto, contesto e output massimi, knowledge cutoff, modalità, livelli di ragionamento e predefinito, temperatura, verbosity, endpoint, funzionalità, strumenti built-in (web search, file search, computer use, MCP…), modalità di elaborazione (Flex, Batch, Fast), prezzo, fascia (`AiModelTier`) e una descrizione «quando usarlo». `Find(model)` risolve alias, snapshot e prefissi di router; `Candidates(requisiti, preferenza)` / `Choose` scelgono per requisiti (`AiModelRequirements`) con ordine `Smartest`, `Cheapest` o `Fastest`. Dati generati da `tools/ModelCatalog`; ogni campo non riportato dalla pagina ufficiale è elencato in `Unverified`.
- `AiModelCapabilities` — regole di chiamata di un modello (temperatura, livelli ammessi, verbosity) e `Plan(...)`, che adatta la richiesta; legge dal catalogo, con una tabella per prefissi per i modelli non schedati.
- Gerarchia `AgentEvent`: `TurnStarted`, `TextDelta`, `ToolCallDispatched`, `ToolCallCompleted`, `ChildAgentStarted`, `ChildAgentCompleted`, `RunCompleted`, `RunError`, `RunSuspended`, `RunCostUpdate`.
- Modelli `AiMessage` / `AiResponse` / `AiRequestOptions` / `AiToolCall` / `AiFunctionCallOutput` / `AiStreamingUpdate` / `AiUsage`.
- Gerarchia `AiTool`: `AiFunctionTool`, `AiWebSearchTool`, `AiFileSearchTool`, `AiCodeInterpreterTool` (i tool nativi del provider, distinti dai custom `IAgentTool`).
- `AgentStateSnapshot` — stato serializzabile dell'orchestratore al momento di Suspend.
- `AgentRunResult` + enum `AgentRunStatus` (`Completed` / `MaxTurnsReached` / `Cancelled` / `Error`).
- `ToolDispatchResult` + `ToolCallLogEntry` + enum `ToolCallValidationStatus`.

## Scenari ipotetici

1. **Strategia di approvazione custom desktop** — un host WPF implementa `IToolExecutionStrategy` mostrando un `MessageBox` di conferma per ogni tool call. Quando l'utente clicca Annulla, ritorna `ToolApprovalDecision.Denied` e l'orchestratore registra la chiamata bloccata senza eseguirla.

2. **Vault cloud su Azure Key Vault** — un Worker server-side implementa `ISecureVault` delegando a `SecretClient` di Azure. Gli adapter dei provider (es. OpenAI) leggono la chiave API via `ISecureVault.GetAsync("openai-api-key")` invece che da `appsettings.json`, ottenendo rotazione automatica.

3. **Telemetria token su Application Insights** — l'host implementa `IAiUsageSink` inoltrando `(model, AiUsage)` a un custom metric. Ogni `RecordAsync` viene chiamata fire-and-forget dopo ogni risposta provider; gli errori non possono mai propagare al loop agentico.

## API stability

Questo pacchetto segue **SemVer stretto**, allineato a `GECO.Omni.Memory.Abstractions`:

| Tipo di modifica | Bump di versione |
|---|---|
| Nuovo metodo su interfaccia esistente | **Major** |
| Nuova proprieta' opzionale su record | Minor |
| Nuovo tipo (record o interfaccia) | Minor |
| Rename / rimozione di qualunque membro pubblico | **Major** |
| Cambio semantico di un campo (regole di validazione, default) | **Major** |
| Cambio parametri primary constructor di un record | **Major** |

### Garanzia di stabilita' V1.x

Tutti i tipi di questo pacchetto sono considerati **public API** a partire da V1.0. Nessun tipo `internal` e' esposto. Le breaking change richiedono major bump e un ciclo di deprecazione di almeno una minor.

### Politica di deprecazione

1. Il membro viene marcato `[Obsolete("Message. Use X instead.", error: false)]` in una minor.
2. Viene rimosso solo nella major successiva.
3. Le note di migrazione finiscono nel changelog del framework.

## Zero-dependency policy

Questo progetto non ha **nessuna** `PackageReference` NuGet oltre al privato `MinVer` (versioning). Qualunque PR che aggiunga una dipendenza runtime verra' respinta in code review. La regola e' assoluta: e' l'unico modo per garantire che la superficie pubblica non si trascini accidentalmente una breaking change da una libreria di terze parti.

## Design notes

- Gli adapter provider che mantengono uno stato emulato (Anthropic, Ollama) usano `IConversationStateStore` per persistere la history e generare un `responseId` sintetico, in modo che il loop dell'orchestratore possa chiamare `ContinueResponseAsync` in modo uniforme.
- Il pattern dei **content parts** (`AiMessage.ContentParts`) consente messaggi multi-modali (testo + immagine) senza ramificare il contratto.
- `AgentStateSnapshot` e' progettato per essere serializzabile in JSON: tutti i campi sono primitivi o record. La Durable Execution (sospensione/ripresa via `resumeToken`) lo richiede.
- `AiTool` (base astratta) include tool sia custom (`AiFunctionTool`, descritti dall'host) sia nativi del provider (`AiWebSearchTool`, `AiFileSearchTool`, `AiCodeInterpreterTool`, descritti dal provider stesso): gli adapter mappano i nativi sul protocollo proprietario.
