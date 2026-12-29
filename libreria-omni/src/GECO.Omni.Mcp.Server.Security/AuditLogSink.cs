using GECO.Omni.Audit;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Mcp.Server.Security;

/// <summary>
/// <see cref="IAuditSink"/> sul registro di audit a catena di hash (<see cref="IAuditLog"/>): ogni invocazione di tool MCP
/// entra nello stesso registro inalterabile delle altre azioni a effetto, invece che in un file a parte. L'attore è il
/// principal (o <c>anonymous</c>), l'azione <c>mcp.tool.call</c>, il bersaglio il nome del tool, l'input l'hash degli argomenti;
/// l'esito è <c>ok</c>/<c>denied</c>/<c>error</c>. Come ogni sink, non lancia: un errore di persistenza si registra e basta.
/// </summary>
public sealed class AuditLogSink(IAuditLog log, ILogger<AuditLogSink>? logger = null) : IAuditSink
{
    /// <summary>Azione scritta nel registro per ogni invocazione.</summary>
    public const string Action = "mcp.tool.call";

    /// <inheritdoc/>
    public async ValueTask WriteAsync(ToolInvocationAudit evt, CancellationToken ct)
    {
        try
        {
            await log.AppendAsync(new AuditEventDraft(
                Actor: evt.PrincipalId ?? "anonymous",
                Action: Action,
                Target: evt.ToolName,
                InputHash: evt.ArgumentsHash,
                Outcome: evt.Outcome), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "[audit] mcp tool call '{Tool}' non registrato nel registro a catena", evt.ToolName);
        }
    }
}
