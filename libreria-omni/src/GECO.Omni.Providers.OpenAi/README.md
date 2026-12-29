# GECO.Omni.Providers.OpenAi

Adapter `IAiResponsesClient` per OpenAI. Wrappa la **Responses API** ufficiale (`/v1/responses`) tramite l'SDK `OpenAI` v2.14 e — quando un `BaseUrl` custom e' configurato — ricade automaticamente su un client Chat Completions per provider compatibili (OpenRouter, Azure OpenAI, LM Studio).

## Scopo

Questo pacchetto e' l'adapter di riferimento dell'architettura: implementa la porta `IAiResponsesClient` dichiarata in `GECO.Omni.Abstractions` mappando l'intero contratto sull'API stateful OpenAI Responses, che e' nativamente compatibile con il loop dell'`AgentOrchestrator` (`previousResponseId`, tool calls, file search builtin su vector store, code interpreter, web search). Il client e' **scoped** (una istanza per request) e crea il `ResponsesClient` SDK in modalita' lazy alla prima chiamata, leggendo l'API key tramite un `Func<string>` — questo consente di iniettare chiavi per-tenant via `IAgenticContextProvider` invece di hardcodarle nei settings. Lo `IAiUsageSink` opzionale riceve i contatori token al termine di ogni chiamata. **IN scope**: mapping bidirezionale fra `AiRequestOptions`/`AiResponse`/`AiToolCall` e i tipi SDK OpenAI, traduzione di tutti i tool nativi (`AiFunctionTool`, `AiWebSearchTool`, `AiFileSearchTool`, `AiCodeInterpreterTool`), gestione streaming via `IAsyncEnumerable<AiStreamingUpdate>`, supporto multi-modale (image parts), fallback Chat Completions per provider OpenAI-compatibili. **OUT of scope**: orchestrazione (e' nel Core), state store conversazione (l'API OpenAI e' stateful server-side), retry policy custom (delegata all'SDK OpenAI o a un eventuale `DelegatingHandler` registrato a monte). Dipendenze: `OpenAI` 2.14.x, `Microsoft.Extensions.DependencyInjection.Abstractions`, `Microsoft.Extensions.Logging.Abstractions`.

## Utilizzo

Registrazione del provider con OpenAI ufficiale:

```csharp
using GECO.Omni.Providers.OpenAi;

services
    .AddGecoOmniCore(s => s.ApiKey = builder.Configuration["GECOOmni:ApiKey"]!)
    .AddOpenAiProvider(o =>
    {
        o.ApiKey          = builder.Configuration["GECOOmni:Providers:OpenAi:ApiKey"]!;
        o.Model           = "gpt-4.1-mini";
        o.Temperature     = 0.2f;
        o.MaxOutputTokens = 4096;
    });
```

Sezione `appsettings.json`:

```jsonc
{
  "GECOOmni": {
    "Providers": {
      "OpenAi": {
        "ApiKey":          "sk-proj-...",
        "Model":           "gpt-4.1-mini",
        "Temperature":     0.2,
        "MaxOutputTokens": 4096
      }
    }
  }
}
```

Registrazione con resolver di chiave per-tenant (preferito in produzione):

```csharp
services.AddOpenAiProvider(
    configure: o => o.Model = "gpt-4.1-mini",
    getApiKey: sp =>
    {
        var ctx = sp.GetRequiredService<IAgenticContextProvider>();
        return ctx.GetApiKey()
            ?? throw new InvalidOperationException("No API key for current tenant");
    });
```

Per provider OpenAI-compatibili (es. OpenRouter, Azure OpenAI, LM Studio) impostare `BaseUrl`: il client passa automaticamente alla rotta Chat Completions:

```csharp
services.AddOpenAiProvider(o =>
{
    o.BaseUrl = "https://openrouter.ai/api/v1";
    o.ApiKey  = builder.Configuration["GECOOmni:Providers:OpenRouter:ApiKey"]!;
    o.Model   = "anthropic/claude-sonnet-4";
});
```

Il provider e' registrato come `keyed scoped` sotto la chiave `"openai"` (override-abile via parametro `providerKey`). L'orchestratore lo recupera via `IAiResponsesClientResolver.GetClient("openai")` quando un `AgentProfile.Provider == "openai"`.

## Superficie pubblica principale

- `OpenAiResponsesClient` — implementazione `IAiResponsesClient` che wrappa `OpenAI.Responses.ResponsesClient` v2.14. Adatta temperature, ragionamento e verbosity al modello con `AiModelCapabilities`. Stateful server-side: usa `previousResponseId` invece di rispedire l'intera history.
- `OpenAiChatCompletionsClient` — client di fallback per la rotta Chat Completions, attivato automaticamente quando `OpenAiProviderOptions.BaseUrl` e' impostato (necessario per OpenRouter, Azure, LM Studio).
- `OpenAiProviderOptions` — config: `ApiKey`, `Model`, `Instructions`, `Temperature`, `MaxOutputTokens`, `ReasoningEffort`, `Verbosity`, `NetworkTimeout`, `MaxRetries`, `BaseUrl` opzionale.
- `OpenRouterProviderOptions` — settings specifici per il preset OpenRouter.
- `GecoOmniOpenAiExtensions.AddOpenAiProvider` — extension method di registrazione (parametri: `configure`, `getApiKey`, `providerKey`).
- `GecoOmniOpenRouterExtensions.AddOpenRouterProvider` — preset OpenRouter (registra il client sotto chiave dedicata).

## Scenari ipotetici

1. **GPT-4.1 con tool search su vector store** — un profilo `kb-search` registra come tool nativo un `AiFileSearchTool` con `VectorStoreIds = ["vs_abc123"]` (un knowledge base caricato su OpenAI Vector Stores). L'orchestratore lo passa al provider; OpenAI esegue la ricerca server-side, il modello cita i chunks e il run torna con `AgentRunResult` e zero round-trip applicativi per la retrieval.

2. **Conversazione multi-turn stateful** — il primo turno chiama `CreateResponseAsync`; l'`AiResponse.Id` ritornato viene usato dall'orchestratore nei turni successivi via `ContinueResponseAsync(previousResponseId, userMessage)`. La history non transita mai dall'applicazione: l'API OpenAI la mantiene server-side, riducendo drasticamente la latenza e il consumo di token su context lunghi.

3. **Multi-tenant con chiavi separate** — l'host registra `OpenAiResponsesClient` come scoped con `getApiKey` che legge da `IAgenticContextProvider.GetApiKey()`. Ogni request HTTP arriva con un `TenantId` diverso; il context provider restituisce la chiave OpenAI di quel tenant; il provider la passa al SDK lazy alla prima chiamata. Billing isolato per tenant, zero modifiche al codice dei tool o dell'orchestratore.

## Design notes

- L'SDK `ResponsesClient` e' attualmente marcato come experimental in OpenAI v2.10 (`#pragma warning disable OPENAI001`). E' la rotta API stateful raccomandata per agenti — quando passera' GA verra' rimosso il `#pragma`.
- La creazione del `ResponsesClient` e' **lazy**: avviene alla prima invocazione, non in costruttore. Cosi' un'istanza scoped non costruita non lancia mai per API key mancante — utile quando il context provider non puo' risolverla per tenant anonimi.
- Per provider OpenAI-compatibili, la rotta Responses non e' ancora disponibile dovunque: il fallback automatico al Chat Completions client (rilevato dalla presenza di `BaseUrl`) permette di usare lo stesso `IAiResponsesClient` con OpenRouter, Azure OpenAI, LM Studio.
- L'`IAiUsageSink` e' fire-and-forget (`_ = _usageSink.RecordAsync(...)`): un sink che lanciasse eccezioni non puo' rompere il loop agentico — e' contratto del sink catturarle internamente.
