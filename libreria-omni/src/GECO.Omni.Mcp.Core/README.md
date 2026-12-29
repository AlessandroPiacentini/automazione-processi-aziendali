# GECO.Omni.Mcp.Core

Engine JSON-RPC + helper di protocollo MCP per GECO.Omni. Provider-agnostico: lavora sopra qualsiasi `IMcpTransport`.

## Scopo

Fornisce i mattoni di protocollo riusati sia lato client sia lato server: `JsonRpcCodec` (serializzatore tunato per il protocollo — camelCase, ignore-null, case-insensitive read), `McpPeer` (loop di lettura sul transport + correlazione request/response per id), `McpException` (mapping a `JsonRpcError`), `McpInitializeHandshake` (logica del metodo `initialize` server-side con negoziazione `protocolVersion`) e `ToolDispatcher` (routing di `tools/list` + `tools/call` verso gli `IMcpServerTool` registrati).

Dipende solo da `GECO.Omni.Mcp.Abstractions` e da `Microsoft.Extensions.Logging.Abstractions`. **Nessuna semantica di trasporto**, **nessuna registrazione DI**: è una libreria di componenti, non un host. Sta in mezzo tra `Abstractions` e gli assembly `Client`/`Server`.

## Utilizzo

`McpPeer` è il punto chiave: gestisce la concorrenza tra read loop e richieste pending.

```csharp
using GECO.Omni.Mcp.Abstractions;
using GECO.Omni.Mcp.Core;

await using var peer = new McpPeer(transport, logger);
await transport.StartAsync(ct);
peer.Start(ct);

// Inviare una request e attendere la response correlata.
var result = await peer.RequestAsync("tools/list", null, ct);

// Notification fire-and-forget.
await peer.NotifyAsync("notifications/initialized", null, ct);

// Lato server: leggere request/notification inbound e rispondere.
await foreach (var msg in peer.ReadRequestsAsync(ct))
{
    if (msg.IsRequest)
        await peer.SendResponseAsync(msg.Id!.Value, computedResult, ct);
}
```

Server-side, l'handshake e il dispatcher si compongono direttamente:

```csharp
var handshake  = new McpInitializeHandshake(serverInfo, capabilities);
var dispatcher = new ToolDispatcher(tools);

var initResult = handshake.Handle(@params, session);
var listResult = dispatcher.BuildListResponse();
var callResult = await dispatcher.CallAsync(@params, session, ct);
```

## Scenari ipotetici

1. **Custom runtime non-DI** — un host vuole istanziare a mano un server MCP senza il package `Server` (es. test integration o tool di debug standalone). Compone `McpPeer` + `McpInitializeHandshake` + `ToolDispatcher` a mano sopra un transport.
2. **Loop di scambio bidirezionale** — un componente deve fare sia richieste outbound sia rispondere a richieste inbound sullo stesso transport. `McpPeer` espone entrambe le direzioni con la corretta multiplexing senza che il chiamante debba gestire `id` o concorrenza.
3. **Reuse del codec** — un middleware vuole serializzare/deserializzare `JsonRpcMessage` con le stesse opzioni del runtime (per log strutturato o snapshot di debug). `JsonRpcCodec.Options` è esposto come `static readonly` riusabile.

## Design notes

- `McpPeer.ReadRequestsAsync` ritorna **solo** request e notification: le response sono internamente routate al `TaskCompletionSource` registrato da `RequestAsync`. I chiamanti non vedono mai response sul read stream.
- `MutableMcpServerSession` (in `Server/McpInitializeHandshake.cs`) è la sessione di default; i tool dipendono dall'interfaccia `IMcpServerSession`, mai dal tipo concreto.
- Versione protocollo MCP preferita: **`2025-06-18`** (costante `McpInitializeHandshake.PreferredProtocolVersion`). L'handshake accetta la versione del client se diversa, senza forzare il preferred.
- `McpException` ha factory helper (`InvalidParams`, `MethodNotFound`, `ToolNotFound`) che producono direttamente lo `JsonRpcError` corretto.
