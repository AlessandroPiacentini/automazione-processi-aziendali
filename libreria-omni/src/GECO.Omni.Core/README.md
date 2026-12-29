# GECO.Omni.Core

Motore di orchestrazione agentica di GECO.Omni — implementa il loop tool-call/response, il sistema dei profili agente, la delegation gerarchica e il wiring DI di tutti i servizi core.

## Scopo

`GECO.Omni.Core` e' il layer di dominio dell'architettura esagonale: dipende esclusivamente da `GECO.Omni.Abstractions` (porte) e fornisce le implementazioni di default per i servizi non-IO (state store in-memory, context provider no-op, strategia auto-approve). Il cuore e' la classe `AgentOrchestrator` che, dato un `AgentProfile` risolto, guida un singolo run di agente: costruzione del system prompt, invocazione del provider LLM via `IAiResponsesClient`, esecuzione delle tool call con gate di approvazione, accumulo di usage e log, e — quando richiesto — sospensione durevole con persistenza dello snapshot via `IOrchestratorStateStore`. Il sistema `AgentProfileBuilder` / `AgentProfileDefinition` / `AgentProfileRegistry` consente di dichiarare profili agente nominati (es. `triage`, `coder`, `distill`) in codice o in `appsettings.json`, ognuno con il proprio sottoinsieme di tool, provider, modello, istruzioni di sistema e policy di delegation. **IN scope**: orchestrazione, gestione profili, dispatcher tool, resolver provider multi-key, vector store context scoped, delegation agent-as-tool. **OUT of scope**: implementazioni concrete di provider LLM (sono in `Providers.*`), tool di business (sono in `Tools.*`), UI (e' in `Blazor` o nei host applicativi). Dipendenze NuGet minime: `Microsoft.Extensions.DependencyInjection` e `Microsoft.Extensions.Logging.Abstractions`.

## Utilizzo

Cablaggio tipico nel `Program.cs` dell'host:

```csharp
using GECO.Omni.Core;
using GECO.Omni.Providers.OpenAi;

services
    .AddGecoOmniCore(s =>
    {
        s.ApiKey = builder.Configuration["GECOOmni:ApiKey"]!;
        s.Model  = "gpt-4.1-mini";
    })
    .AddOpenAiProvider(o => o.ApiKey = builder.Configuration["GECOOmni:ApiKey"]!);

// Profili agente dichiarati in codice (opzionali — possono anche venire da config)
services.AddAgentProfile("triage", b => b
    .UseProvider("openai")
    .AddTool<MyClassifierTool>()
    .UseDelegation(maxDepth: 2));

services.AddAgentProfile("coder", b => b
    .UseProvider("openai")
    .AddTool<MyEditFileTool>()
    .AddTool<MyRunBuildTool>());
```

Sezione `appsettings.json` corrispondente (gli stessi profili possono essere definiti o sovrascritti via configurazione):

```jsonc
{
  "GECOOmni": {
    "ApiKey": "sk-...",
    "Model":  "gpt-4.1-mini",
    "Agents": {
      "triage": {
        "Provider":           "openai",
        "Model":              "gpt-4.1-mini",
        "MaxTurns":           5,
        "SystemInstructions": "Classifica la richiesta utente e delega...",
        "ToolChoice":         "auto"
      },
      "coder": {
        "Provider":           "openai",
        "Model":              "gpt-4.1",
        "MaxTurns":           20,
        "Tools":              [ "edit_file", "run_build" ]
      }
    }
  }
}
```

Esecuzione di un run agentico:

```csharp
public sealed class ChatEndpoint(IAgentOrchestratorFactory factory)
{
    public async IAsyncEnumerable<AgentEvent> ChatAsync(string userMessage)
    {
        var orchestrator = factory.Create("triage");
        await foreach (var ev in orchestrator.RunStreamingAsync(userMessage))
            yield return ev;
    }
}
```

## Superficie pubblica principale

- `AgentOrchestrator` — esegue un run agentico: `RunAsync`, `RunStreamingAsync`, `ResumeStreamingAsync`. Risolve il client provider via `IAiResponsesClientResolver` in base al `Profile.Provider`.
- `IAgentOrchestratorFactory` + `AgentOrchestratorFactory` — crea istanze di orchestratore vincolate a un profilo nominato (`Create(name)` / `CreateDefault()`).
- `AgentProfile` / `AgentProfileDefinition` / `AgentProfileBuilder` / `AgentProfileRegistry` — sistema dichiarativo dei profili agente. Il builder e' fluente (`UseProvider`, `AddTool<T>`, `AddContributor<T>`, `UseDelegation`, `NoTools`).
- `DelegateToAgentTool` — tool builtin che consente a un agente di delegare un task a un sub-agente sotto un diverso profilo (agent-as-tool). Supporta sospensione propagata: se il figlio si sospende per approval, il padre sospende e il resume token del figlio viene salvato in `IChildSuspensionStore`.
- `AgentToolDispatcher` — esegue una singola `AiToolCall` invocando il `IAgentTool` corrispondente; raccoglie tracing OpenTelemetry e durata.
- `AgentExecutionControl` — servizio scoped di controllo runtime: `Pause`, `Resume`, `InjectMessage` (iniezione utente durante un run).
- `IAiResponsesClientResolver` + `AiResponsesClientResolver` — risolve un `IAiResponsesClient` da una chiave provider (`"openai"`, `"anthropic"`, `"ollama"`...).
- `IVectorStoreContextAccessor` + `VectorStoreContextAccessor` — accesso scoped alla lista di `VectorStoreDescriptor` validi per il run corrente; i tool leggono i descriptor da qui senza conoscere la sorgente.
- `InMemoryConversationStateStore` / `InMemoryOrchestratorStateStore` / `InMemoryChildSuspensionStore` — implementazioni in-memory dei tre store. Sostituibili da implementazioni persistenti (Redis, SQL) registrate prima di `AddGecoOmniCore`.
- `GecoOmniSettings` + `AgentConfiguration` — modello settings legato a `GECOOmni:*` di `appsettings.json`.
- `GecoOmniCoreExtensions.AddGecoOmniCore` / `AddAgentProfile` — extension methods di registrazione.

## Scenari ipotetici

1. **Triage con delegation** — un profilo `triage` riceve la richiesta utente, decide se delegare a `coder` (per task di scrittura codice) o a `analyst` (per query SQL). `DelegateToAgentTool` istanzia il sub-orchestratore con la propria scelta di tool; gli eventi del figlio sono propagati al padre via callback per render in real-time nella UI.

2. **Sospensione durevole su create_pull_request** — un tool sensibile (es. apertura PR) ha la strategia `IToolExecutionStrategy` che ritorna `Suspend`. L'orchestratore serializza l'`AgentStateSnapshot` via `IOrchestratorStateStore` (in produzione: Redis), emette `RunSuspended(resumeToken)` e termina pulitamente. Quando l'approver clicca "Approva" nella dashboard, il backend chiama `ResumeStreamingAsync(resumeToken)` e il run riprende esattamente dove si era fermato.

3. **Switch provider per profilo** — il profilo `chat` usa OpenAI per qualita', mentre `distill` (consolidamento memoria) usa Ollama locale per costo zero. Entrambi i provider sono registrati come keyed services; il resolver seleziona automaticamente il client corretto in base a `AgentProfile.Provider`. Un singolo host serve entrambi i workload con una sola DI tree.

## Design notes

- L'orchestratore **non** mantiene stato interno tra run: e' ricreato per ogni richiesta dalla factory. Lo stato durevole vive esclusivamente nei tre store (`IConversationStateStore`, `IOrchestratorStateStore`, `IChildSuspensionStore`).
- `AgentOrchestrator.DefaultProviderKey = "openai"` — un profilo senza `Provider` esplicito usa OpenAI. Cambiare default richiederebbe una breaking change.
- Il merge config/codice in `AgentProfileDefinition` segue regole prevedibili: i campi in `GECOOmni:Agents:<name>` sovrascrivono quelli dichiarati in `AddAgentProfile(...)`. L'array `Tools` (string[] di nomi tool case-insensitive) e' il punto di filtraggio piu' usato in produzione.
- `IncludeAll = true` quando un profilo non specifica ne' tool ne' contributor ne' `NoTools()`: usato per il profilo `default` e per agenti generalisti. Profili che vogliono essere LLM-only (es. distillazione) devono chiamare esplicitamente `NoTools()` per evitare il fallback IncludeAll.
- `LowTurnsWarning` viene iniettato come messaggio Developer quando mancano `LowTurnsThreshold` turni al `MaxTurns`: nudge per indurre il modello a chiudere prematuramente piuttosto che fallire con `MaxTurnsReached`.
