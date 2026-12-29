using System.Runtime.CompilerServices;
using GECO.Omni.Abstractions;

namespace GECO.Omni.Audit;

/// <summary>
/// Collega lo stream di eventi di un run agentico (<c>AgentOrchestrator.RunStreamingAsync</c>,
/// tipi in <see cref="GECO.Omni.Abstractions"/>) all'audit log (Passo 3 di T-00.4.2: "ogni
/// ToolDispatchResult/azione a effetto → AppendAsync"). Wiring lato host, non un'intercettazione
/// nell'orchestratore: chi guida una conversazione reale avvolge il proprio stream con
/// <see cref="TapToolCallsAsync"/> — nessuna modifica a <c>GECO.Omni.Core</c>.
/// </summary>
public static class AgentEventAuditExtensions
{
    /// <summary>
    /// Restituisce <paramref name="events"/> inalterato, registrando in <paramref name="auditLog"/>
    /// un evento per ogni <see cref="ToolCallCompleted"/> osservato nello stream.
    /// </summary>
    public static async IAsyncEnumerable<AgentEvent> TapToolCallsAsync(
        this IAsyncEnumerable<AgentEvent> events,
        IAuditLog auditLog,
        string actor,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(auditLog);

        await foreach (var ev in events.WithCancellation(ct).ConfigureAwait(false))
        {
            if (ev is ToolCallCompleted completed)
            {
                await auditLog.AppendAsync(new AuditEventDraft(
                    Actor: actor,
                    Action: completed.ToolName,
                    Target: completed.Result.LogEntry.ToolName ?? completed.ToolName,
                    Outcome: completed.Result.LogEntry.ValidationStatus.ToString()), ct).ConfigureAwait(false);
            }

            yield return ev;
        }
    }
}
