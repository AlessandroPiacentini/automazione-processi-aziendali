using System.Text.Json;
using GECO.Omni.Workforce;

namespace GECO.Omni.Workforce.Storage.Sqlite.Tests;

internal sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class PermissiveMessagePolicy : IMessagePolicy
{
    public string? RejectReason { get; set; }
    public MessageVerdict Evaluate(BusMessage message) => RejectReason is null ? MessageVerdict.Ok : MessageVerdict.Reject(RejectReason);
}

internal sealed class RecordingAudit : IWorkforceAudit
{
    public List<WorkforceAuditEvent> Events { get; } = [];
    public bool Fail { get; set; }

    public ValueTask<string> AppendAsync(WorkforceAuditEvent auditEvent, CancellationToken ct = default)
    {
        if (Fail) throw new InvalidOperationException("audit giù");
        lock (Events) Events.Add(auditEvent);
        return ValueTask.FromResult("evt");
    }

    public ValueTask<AuditVerification> VerifyAsync(string tenant, CancellationToken ct = default) => ValueTask.FromResult(new AuditVerification(true, Events.Count, null));
    public ValueTask<IReadOnlyList<RecordedAuditEvent>> GetTraceAsync(string tenant, string traceId, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<RecordedAuditEvent>>([]);
    public ValueTask<IReadOnlyList<RecordedAuditEvent>> GetRecentAsync(string tenant, int take, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<RecordedAuditEvent>>([]);
}

internal static class Msgs
{
    public static readonly DateTimeOffset T0 = new(2026, 11, 17, 9, 0, 0, TimeSpan.Zero);

    public static BusMessage Make(string id, string from = "agent:ops.calendario", string to = "user", MessageType type = MessageType.Notify,
        string tenant = "personale", string trace = "trc_1", string? correlation = null, NotificationPriority priority = NotificationPriority.Normal,
        DateTimeOffset? expires = null, ExpiryAction? onExpire = null, string payload = "{\"text\":\"ciao\"}") =>
        new(id, trace, "spn_" + id, null, correlation, tenant, BusAddress.TryParse(from)!.Value, BusAddress.TryParse(to)!.Value, type, priority,
            TrustLevel.Internal, JsonDocument.Parse(payload).RootElement.Clone(),
            type is MessageType.ApprovalRequest or MessageType.Complete or MessageType.Delegate or MessageType.Escalate ? new DecisionRecord("Motivazione di prova abbastanza lunga", [], []) : null,
            expires, onExpire, T0);
}
