# GECO.Omni.Mcp.Server

Runtime **server-side** dello stack MCP per GECO.Omni: handshake, dispatch dei tool, middleware di policy e audit. Transport-agnostico.

## Scopo

Tre artefatti principali:

- `McpServerRuntime` — engine che possiede il read loop, gestisce i metodi built-in (`initialize`, `tools/list`, `tools/call`, `ping`) e applica il middleware policy/audit/scrubbing intorno a ogni `tools/call`. Genera `correlationId` per ogni invocazione e hash SHA-256 degli argomenti per audit.
- `McpServerOptions` — POCO di configurazione: `Name`, `Version`, `ShutdownGraceTimeout`.
- Extension `AddMcpServer(...)` + `AddMcpServerTool<T>()` — wiring DI completo. Registra runtime, `McpServerHostedService` (per start/stop col ciclo di vita dell'host), e default permissive per `IPolicyGate`/`IAuditSink`/`IPrincipalResolver`/`SecretScrubber`.

Dipende da `Mcp.Abstractions`, `Mcp.Core`, `Mcp.Server.Security`. **Non** include alcun transport: il consumer deve registrare un `IMcpTransport` da uno degli assembly `Mcp.Transport.*` (Stdio, HttpSse, InMemory) o uno proprio.

## Utilizzo

```csharp
using GECO.Omni.Mcp.Abstractions;
using GECO.Omni.Mcp.Server.Extensions;
using GECO.Omni.Mcp.Transport.Stdio;

services.AddSingleton<IMcpTransport, StdioServerTransport>();
services.AddMcpServer(opts =>
{
    opts.Name    = "my-mcp-server";
    opts.Version = "1.2.0";
});

services.AddMcpServerTool<EchoTool>();
services.AddMcpServerTool<DbQueryTool>();
```

`appsettings.json` non è il driver primario (le opzioni sono per-host), ma `McpServerOptions` può essere bindato da `IConfiguration` con `services.Configure<McpServerOptions>(config.GetSection("Mcp:Server"))` se l'app preferisce quel flow.

I default registrati con `TryAdd` (sovrascrivibili dal consumer):

- `IPolicyGate` → `AllowAllPolicyGate`
- `IAuditSink` → `NullAuditSink`
- `IPrincipalResolver` → `AnonymousPrincipalResolver`
- `SecretScrubber` → default

## Scenari ipotetici

1. **Esporre tool GECO.Omni a un client esterno via stdio** — un eseguibile spawned da Claude Desktop o da un altro orchestratore MCP: si registra `StdioServerTransport`, gli `IMcpServerTool` desiderati, e l'host runno in un container o come child process.
2. **Server MCP web multi-tenant** — `HttpSseServerTransport` + `CapabilityPolicyGate` + `JsonlAuditSink`: ogni tool call viene auditata con principal e durata; le policy di lettura/scrittura derivano dalle annotation dei tool.
3. **In-process echo per testing** — `InMemoryTransportPair` con un `McpServerRuntime` su un endpoint e un `McpClient` sull'altro; nessun JSON roundtrip, ideale per integration test della superficie tool.

## Design notes

- Ogni request è gestita in un `Task.Run` separato: i tool call sono concorrenti per design. Il `MutableMcpServerSession` è **singolo per runtime** — l'attuale design supporta una sessione per transport (corretto per stdio; per HTTP-SSE va una sessione per connessione, gestita dal registry del transport).
- Notification inbound sono ignorate dopo il log debug. Solo request producono response.
- L'`AuditSink` è invocato sia su successo che su errore: outcome `ok` | `denied` | `error`. Lo scrubber rimuove le credenziali prima del log degli argomenti; l'hash SHA-256 degli args **non scrubbed** consente correlazione senza esposizione.
- `PolicyDeniedException` viene mappata a `JsonRpcErrorCodes.PolicyDenied` (-32002) con `data.tool` valorizzato — il client riconosce il diniego e può presentarlo all'utente.
- Il runtime **non** chiama esplicitamente `IPolicyGate.AuthorizeAsync` nel codice mostrato: la cross-cutting concern viene attualmente esercitata via decorator del tool o gating downstream. Verificare l'integrazione concreta col gate prima di affidarsene per autorizzazione hard.
