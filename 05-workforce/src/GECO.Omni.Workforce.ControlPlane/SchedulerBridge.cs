using System.Globalization;
using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Orchestration;
using GECO.Omni.Workforce.Scheduling;

namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>La vista dei nodi per <c>/nodi</c>, costruita su Registry e Scheduler.</summary>
public sealed class NodeStatusView(NodeApi api) : INodeStatusView
{
    /// <inheritdoc />
    public async ValueTask<(IReadOnlyList<NodeStatusLine> Nodes, IReadOnlyList<TaskStatusLine> Tasks)> GetAsync(CancellationToken ct = default)
    {
        var nodes = api.Nodes.Snapshot().Select(n => new NodeStatusLine(n.Id, StatusName(n.Status), n.ActiveSessions, n.Manifest.Limiti.SessioniParallele, n.Manifest.WakeOnLan is not null)).ToList();
        var tasks = (await api.Scheduler.ListActiveAsync(ct).ConfigureAwait(false))
            .Select(t => new TaskStatusLine(t.Id, t.AgentId, t.State.ToString().ToLowerInvariant(), t.NodeId, t.Note)).ToList();
        return (nodes, tasks);
    }

    /// <inheritdoc />
    public async ValueTask<string> WakeAsync(string nodeId, CancellationToken ct = default) => await api.Scheduler.WakeNodeAsync(nodeId, ct).ConfigureAwait(false);

    private static string StatusName(NodeStatus s) => s switch
    {
        NodeStatus.Online => "online",
        NodeStatus.Busy => "busy",
        NodeStatus.Draining => "draining",
        NodeStatus.Suspended => "sospeso",
        _ => "offline",
    };
}

/// <summary>Trasforma ciò che lo Scheduler segnala (SLA scaduto, fallimenti, requeue, richieste di accensione) in messaggi al CEO sul bus (sempre auditati dal bus).</summary>
public sealed class SchedulerNotifier(IAgentBus bus, TimeProvider time)
{
    /// <summary>Avvisa il CEO di ciò che è successo in un giro.</summary>
    public async ValueTask NotifyAsync(SchedulingReport report, CancellationToken ct = default)
    {
        foreach (var t in report.SlaBreached)
            await SendAsync(t, $"Il compito di {t.AgentId} aspetta da troppo: nessun nodo adatto è disponibile ({t.Note ?? "in coda"}). Scadenza SLA superata.", NotificationPriority.Normal, ct).ConfigureAwait(false);
        foreach (var t in report.Failed)
            await SendAsync(t, $"Sir, il compito di {t.AgentId} non può partire: {t.Note?.TrimEnd('.')}.", NotificationPriority.Normal, ct).ConfigureAwait(false);
        foreach (var t in report.Requeued)
            await SendAsync(t, $"Il nodo che eseguiva il compito di {t.AgentId} non risponde più: lo rimetto in coda{(t.Checkpoint is null ? string.Empty : " dall'ultimo punto salvato")}.", NotificationPriority.Normal, ct).ConfigureAwait(false);
        foreach (var (t, candidates) in report.AskCeo)
            await SendAsync(t, $"Per il compito di {t.AgentId} serve un nodo spento: {string.Join(", ", candidates)}. Per accenderlo scrivi /nodi sveglia {candidates[0]}", NotificationPriority.Normal, ct).ConfigureAwait(false);
    }

    private async ValueTask SendAsync(ScheduledTask task, string text, NotificationPriority priority, CancellationToken ct)
    {
        var payload = JsonSerializer.SerializeToElement(new { testo = text, categoria = "alert" });
        var message = new BusMessage(Ids.New("msg"), task.Id, Ids.New("spn"), null, task.Id, task.Tenant, BusAddress.SystemComponent("scheduler"), BusAddress.User, MessageType.Notify, priority,
            TrustLevel.Internal, payload, null, null, null, time.GetUtcNow());
        await bus.PublishAsync(message, ct).ConfigureAwait(false);
    }
}
