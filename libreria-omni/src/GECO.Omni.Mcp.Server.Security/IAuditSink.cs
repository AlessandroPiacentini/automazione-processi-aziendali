using System.Text.Json;
using GECO.Omni.Mcp.Abstractions;

namespace GECO.Omni.Mcp.Server.Security;

/// <summary>
/// Writes audit records for every tool invocation. Implementations: JSONL file
/// sink, OpenTelemetry exporter, no-op sink for tests. Sinks must NOT throw —
/// audit failure is logged but does not affect the call.
/// </summary>
public interface IAuditSink
{
    ValueTask WriteAsync(ToolInvocationAudit evt, CancellationToken ct);
}

/// <summary>
/// Single audit record for a tool invocation (with scrubbed arguments). Not the tamper-evident chain entry
/// <c>GECO.Omni.Audit.AuditEvent</c>: <see cref="AuditLogSink"/> bridges the two.
/// </summary>
public sealed record ToolInvocationAudit(
    DateTimeOffset Timestamp,
    string         CorrelationId,
    string?        PrincipalId,
    string         ToolName,
    string?        Family,
    string         Outcome,             // "ok" | "denied" | "error"
    long           DurationMs,
    JsonElement    ArgumentsScrubbed,
    string         ArgumentsHash,
    string?        ErrorMessage,
    string?        ErrorClass);

/// <summary>Default no-op audit sink (logs nothing). Useful for tests.</summary>
public sealed class NullAuditSink : IAuditSink
{
    public ValueTask WriteAsync(ToolInvocationAudit evt, CancellationToken ct) => ValueTask.CompletedTask;
}
