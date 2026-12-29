# GECO.Omni.Mcp.Abstractions

Contratti pubblici stabili del sottosistema MCP di GECO.Omni: busta JSON-RPC, transport, superficie dei tool server-side, sessione e principal.

## Scopo

Definisce le **interfacce e i record** che ogni altro assembly MCP consuma: `JsonRpcMessage` (envelope JSON-RPC 2.0), `JsonRpcError` + `JsonRpcErrorCodes` (codici standard ed estensioni MCP), `IMcpTransport` (stream inbound/outbound astratto, agnostico al filo), `IMcpServerTool` + `McpToolCallRequest`/`Result` (superficie di un tool esposto da un server), `IMcpServerSession` + `IMcpPrincipal` (stato per-sessione e identità). Include anche i descriptor `McpServerInfo`, `McpServerCapabilities`, `McpToolDescriptor`, `McpResourceDescriptor` usati durante l'handshake e la discovery.

Zero dipendenze NuGet: solo `System.Text.Json` dal BCL. È il **layer più basso** della stack MCP — può essere referenziato anche da assembly che non vogliono trascinare il runtime (es. test, contratti pubblicati separatamente).

## Utilizzo

Riferimento tipico da un assembly che implementa un transport o un tool:

```xml
<ProjectReference Include="..\GECO.Omni.Mcp.Abstractions\GECO.Omni.Mcp.Abstractions.csproj" />
```

```csharp
using GECO.Omni.Mcp.Abstractions;

public sealed class EchoTool : IMcpServerTool
{
    public string Name        => "echo";
    public string? Title      => "Echo";
    public string Description => "Returns the input text unchanged.";
    public JsonElement InputSchema  { get; } = /* JSON Schema 2020-12 */;
    public JsonElement? OutputSchema => null;
    public IReadOnlyDictionary<string, object?> Annotations { get; } =
        new Dictionary<string, object?> { ["readOnlyHint"] = true };

    public ValueTask<McpToolCallResult> InvokeAsync(McpToolCallRequest req, CancellationToken ct)
    {
        var text = req.Arguments.GetProperty("text").GetString() ?? "";
        return ValueTask.FromResult(McpToolCallResult.Text(text));
    }
}
```

`JsonRpcMessage` discrimina request/notification/response in base alla combinazione di `Id`/`Method`/`Result`/`Error` — vedi le proprietà `IsRequest`, `IsNotification`, `IsResponse` e i factory statici `Request`, `Notification`, `Success`, `Failure`.

## Scenari ipotetici

1. **Implementare un transport custom** — un consumer scrive un `IMcpTransport` per un canale proprietario (named pipe, WebSocket); dipende solo da Abstractions e funziona con qualsiasi engine sopra (`McpPeer`, `McpServerRuntime`, `McpClient`).
2. **Esporre un tool server-side** — un'app definisce uno o più `IMcpServerTool`, li registra nel DI, e il runtime li monta automaticamente senza che l'app dipenda dal `Server` package se vuole solo definire i contratti.
3. **Contratti condivisi cross-process** — un client esterno che parla con un server GECO.Omni può linkare solo `Abstractions` per accedere ai record dei descriptor, senza tirarsi dietro il transport o il dispatcher.

## Design notes

- `JsonRpcMessage` è un singolo record per tutti e quattro i kind del protocollo: la discriminazione è runtime, non typed. Scelta deliberata per allinearsi alla specifica JSON-RPC 2.0 e mantenere la serializzazione triviale.
- `JsonRpcErrorCodes` include i codici standard (`-32700..-32603`) e l'estensione MCP-specific (`-32000..-32003`): `ToolNotFound`, `ToolExecutionError`, `PolicyDenied`, `InvalidSession`.
- `IMcpTransport` **non correla** request e response (compito del codec/peer). Espone solo un read stream caldo + un send serializzato.
- Le `Annotations` dell'`IMcpServerTool` seguono la spec MCP 2025-06-18 (`readOnlyHint`, `destructiveHint`, `idempotentHint`, `openWorldHint`) e sono usate dai policy gate per decisioni di autorizzazione.
