# GECO.Omni.Mcp.Transport.Stdio

Transport stdio per MCP: ogni messaggio JSON-RPC è una **riga** su stdin/stdout. Modalità server (in-process) e modalità client (spawn di un processo figlio).

## Scopo

Due implementazioni di `IMcpTransport`:

- `StdioServerTransport` — destinato a un eseguibile **spawned da un client MCP**. Legge righe JSON-RPC da `Console.In`, scrive risposte e notification su `Console.Out`. I log dell'applicazione devono andare **solo** su `Console.Error`: stdout è riservato al protocollo. Costruttore accetta `TextReader`/`TextWriter` opzionali per test.
- `StdioClientTransport` — usato da un'app che vuole **avviare** un server MCP esterno (es. `npx @modelcontextprotocol/server-filesystem`). Spawna un `Process` con stdin/stdout/stderr redirected, mantiene un `SemaphoreSlim` per serializzare le write, forwarda stderr del child su `ILogger`.
- `WindowsJobObject` — wrapper P/Invoke (`AllowUnsafeBlocks = true`) che assegna il child a un Job Object Windows con `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`: garantisce kill atomico dell'intero subtree quando il processo padre muore, anche per `kill -9` o crash.

Dipende da `Mcp.Abstractions` e `Mcp.Core` (per `JsonRpcCodec`). Non-Windows: il fallback è `Process.Kill(entireProcessTree: true)`, che è best-effort.

## Utilizzo

**Lato server** (eseguibile MCP che parla con un client):

```csharp
using GECO.Omni.Mcp.Abstractions;
using GECO.Omni.Mcp.Server.Extensions;
using GECO.Omni.Mcp.Transport.Stdio;

var builder = Host.CreateApplicationBuilder(args);

// CRITICO: log su stderr, mai su stdout.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services.AddSingleton<IMcpTransport, StdioServerTransport>();
builder.Services.AddMcpServer();
builder.Services.AddMcpServerTool<EchoTool>();

await builder.Build().RunAsync();
```

**Lato client** (app Omni che spawna un server MCP):

```csharp
using GECO.Omni.Mcp.Transport.Stdio;
using GECO.Omni.Mcp.Client.Extensions;

services.AddMcpServerConnection(
    clientName: "filesystem",
    transportFactory: sp => new StdioClientTransport(
        new StdioClientOptions
        {
            Command          = "npx",
            Arguments        = ["-y", "@modelcontextprotocol/server-filesystem", "/data"],
            Environment      = new Dictionary<string, string> { ["NODE_ENV"] = "production" },
            WorkingDirectory = "/srv/app",
        },
        sp.GetRequiredService<ILogger<StdioClientTransport>>()));
```

## Scenari ipotetici

1. **Esporre Omni come MCP server CLI** — un eseguibile .NET 10 che si auto-registra in Claude Desktop o in un altro orchestratore: stdio è il transport canonico per l'uso desktop.
2. **Usare un server MCP Node/Python di terze parti** — il client transport spawna il processo e il Job Object Windows garantisce che se l'app Omni muore (crash, debugger detach) il child non rimanga zombie.
3. **Test del protocollo con stream in-memory** — `StdioServerTransport` accetta `TextReader`/`TextWriter` custom (default: `Console.In`/`Out`): si può iniettare un `StringReader` con una sequenza di linee JSON-RPC per testare la parsing/error handling.

## Design notes

- **Stdout è il canale del protocollo**: qualunque `Console.WriteLine` accidentale rompe il client che parsa righe JSON. Il `McpServerHostBuilder` (nel package legacy `GECO.Omni.Mcp`) forza già il routing dei log su stderr; chi usa `StdioServerTransport` direttamente deve farlo a mano.
- Le linee vuote o whitespace-only vengono ignorate (skip senza warning). Linee non-JSON triggherano un warning ma non rompono il loop — robustezza pragmatica per stderr leak occasionali del peer.
- `StdioClientTransport.StopAsync` chiude lo stdin del child (graceful shutdown signal), attende **2 secondi**, poi forza `Kill(entireProcessTree: true)`. Su Windows il Job Object subentra alla dispose del transport.
- `WindowsJobObject` può fallire (es. processo già in un altro Job, permessi insufficienti): il transport logga warning e continua col fallback `entireProcessTree`. Non è bloccante.
- Encoding: il transport usa il default di `Console`/`TextReader.ReadLineAsync`. In ambienti con encoding non-UTF-8 conviene impostare `Console.OutputEncoding = Encoding.UTF8` esplicitamente nel main del server.
