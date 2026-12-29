# GECO.Omni.Mcp.Server.Security

Policy gate, principal resolver, audit sink e secret scrubber per il server MCP di GECO.Omni. Cross-cutting concerns separati dal runtime per consentire override granulare.

## Scopo

Quattro contratti più implementazioni di default:

- `IPolicyGate` — autorizza/nega una tool call prima dell'esecuzione. Implementazioni: `AllowAllPolicyGate` (permissivo, default per dev/stdio), `CapabilityPolicyGate` (decide in base alle annotation MCP `readOnlyHint`/`destructiveHint` e a `requiredCapabilities` confrontate con le claim del principal).
- `IAuditSink` — scrive un record per ogni invocazione (`AuditEvent` con timestamp, correlationId, principal, tool, outcome, durata, args scrubbed + hash). Implementazioni: `NullAuditSink` (no-op), `JsonlAuditSink` (append JSON-lines su file, lock-free via semaforo).
- `IPrincipalResolver` — risolve un `IMcpPrincipal` dalle credenziali transport-level (Bearer, mTLS, header custom). Default: `AnonymousPrincipalResolver` (sempre `null` — il transport stdio non auth-ifica). Helper: `StaticPrincipal` per scenari fissi.
- `SecretScrubber` — sostituisce in un `JsonElement` i valori sensibili con `"[REDACTED]"`. Match sia per nome di campo (password/secret/token/key/pwd/connection/authorization/bearer/pat) sia per shape del valore (Bearer prefix, JWT three-segment, PEM marker).

Dipende solo da `Mcp.Abstractions` e `Mcp.Core`. Pacchetto separato dal `Server` perché spesso è il punto di **override**: chi customizza la security non deve forkare il runtime.

## Utilizzo

```csharp
using GECO.Omni.Mcp.Server.Security;

services.AddSingleton<IPolicyGate>(_ => new CapabilityPolicyGate(new CapabilityPolicyOptions
{
    AllowDestructive = false,
    ReadOnlyOnly     = false,
}));

services.AddSingleton<IAuditSink>(sp => new JsonlAuditSink(
    path:   "/var/log/geco-mcp/audit.jsonl",
    logger: sp.GetRequiredService<ILogger<JsonlAuditSink>>()));

services.AddSingleton<IPrincipalResolver, MyBearerPrincipalResolver>();
```

Vanno registrati **prima** di `AddMcpServer(...)` — `Server` usa `TryAdd` per i fallback, quindi le tue registrazioni vincono.

## Scenari ipotetici

1. **Server stdio dev senza policy** — i default (`AllowAll` + `NullAudit` + `Anonymous`) sono sufficienti: il transport stdio è già confinato al processo che lo ha spawned, l'autorizzazione vive a un livello sopra.
2. **Server HTTP-SSE multi-tenant** — `CapabilityPolicyGate` con `AllowDestructive = false` blocca per default ogni tool annotato `destructiveHint`; un `IPrincipalResolver` custom legge un JWT Bearer e popola le claim usate per il match `requiredCapabilities`.
3. **Audit forensico** — `JsonlAuditSink` scrive ogni call su file rotato esternamente (logrotate, Fluent Bit). Lo `SecretScrubber` garantisce che password/token negli args non finiscano nel log; l'hash SHA-256 lato runtime consente di correlare a posteriori senza esposizione.

## Design notes

- L'`IAuditSink` **non deve mai throware**: l'audit failure è loggata dal sink ma non interrompe il flow del tool call. Il contratto è esplicito per evitare DoS via audit storage giù.
- `CapabilityPolicyGate` legge `requiredCapabilities` come `IEnumerable<object?>` dentro le annotation e ne estrae le stringhe — il formato corrisponde al deserialization JSON-into-Dictionary di STJ.
- Lo `SecretScrubber` lavora su una **copia** del payload via `JsonNode.Parse`/`ToJsonString`: non muta l'input. Costo non trascurabile su payload grossi; viene invocato una volta per call.
- `JsonlAuditSink` serializza scritture con `SemaphoreSlim(1, 1)`: thread-safe ma non multi-process. Per scenari multi-istanza usare un sink che parla con un broker (OpenTelemetry, Fluentd) o file separati per istanza.
- `StaticPrincipal` è utile per impostare un'identità fissa in test o in scenari dove l'auth è già stata risolta upstream (es. sidecar che inietta header trusted).
