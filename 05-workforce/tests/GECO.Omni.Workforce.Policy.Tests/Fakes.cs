using System.Text.Json;
using GECO.Omni.Workforce;
using GECO.Omni.Workforce.Domain;

namespace GECO.Omni.Workforce.Policy.Tests;

internal sealed class FakeRegistry : IAgentRegistry
{
    private readonly List<AgentRecord> _agents = [];
    public Exception? Throw { get; set; }

    public FakeRegistry Add(AgentRecord record) { _agents.Add(record); return this; }

    public AgentRecord? Find(string tenant, string agentId)
    {
        if (Throw is not null) throw Throw;
        return _agents.FirstOrDefault(a => a.Identity.TenantId == tenant && a.Identity.AgentId == agentId);
    }

    public IReadOnlyList<AgentRecord> List(string tenant) => _agents.Where(a => a.Identity.TenantId == tenant).ToList();
}

internal sealed class FakeApprovals : IApprovalStore
{
    public List<ApprovalRecord> Records { get; } = [];

    public ValueTask CreateAsync(ApprovalRecord request, CancellationToken ct = default) { Records.Add(request); return ValueTask.CompletedTask; }

    public ValueTask<ApprovalRecord?> GetAsync(string approvalId, CancellationToken ct = default) =>
        ValueTask.FromResult(Records.FirstOrDefault(r => r.Id == approvalId));

    public ValueTask<bool> DecideAsync(string approvalId, ApprovalStatus status, string decidedBy, string? note, DateTimeOffset at, CancellationToken ct = default)
    {
        var i = Records.FindIndex(r => r.Id == approvalId && r.Status == ApprovalStatus.Pending);
        if (i < 0) return ValueTask.FromResult(false);
        Records[i] = Records[i] with { Status = status, DecidedBy = decidedBy, Note = note, UsableUntil = at.AddMinutes(30) };
        return ValueTask.FromResult(true);
    }

    public ValueTask<bool> MarkExpiredAsync(string approvalId, DateTimeOffset at, CancellationToken ct = default)
    {
        var i = Records.FindIndex(r => r.Id == approvalId && r.Status == ApprovalStatus.Pending);
        if (i < 0) return ValueTask.FromResult(false);
        Records[i] = Records[i] with { Status = ApprovalStatus.Expired };
        return ValueTask.FromResult(true);
    }

    public ValueTask<ApprovalRecord?> TryConsumeAsync(AgentIdentity agent, string capability, string toolName, string argumentsHash, DateTimeOffset now, CancellationToken ct = default)
    {
        var i = Records.FindIndex(r => r.Status == ApprovalStatus.Approved && r.Agent == agent && r.Capability == capability
            && r.ToolName == toolName && r.ArgumentsHash == argumentsHash && r.UsableUntil >= now);
        if (i < 0) return ValueTask.FromResult<ApprovalRecord?>(null);
        Records[i] = Records[i] with { Status = ApprovalStatus.Consumed };
        return ValueTask.FromResult<ApprovalRecord?>(Records[i]);
    }
}

internal sealed class FakeBudget : IBudgetLedger
{
    public long Used { get; set; }
    public ValueTask RecordAsync(AgentIdentity agent, TokenUsage usage, DateTimeOffset at, CancellationToken ct = default) => ValueTask.CompletedTask;
    public ValueTask<BudgetUsage> GetDailyAsync(AgentIdentity agent, DateTimeOffset at, CancellationToken ct = default) => ValueTask.FromResult(new BudgetUsage(Used, 0));
}

internal sealed class FakeAudit : IWorkforceAudit
{
    public List<WorkforceAuditEvent> Events { get; } = [];
    public bool Fail { get; set; }

    public ValueTask<string> AppendAsync(WorkforceAuditEvent auditEvent, CancellationToken ct = default)
    {
        if (Fail) throw new InvalidOperationException("disco pieno");
        Events.Add(auditEvent);
        return ValueTask.FromResult("evt_" + Events.Count);
    }

    public ValueTask<AuditVerification> VerifyAsync(string tenant, CancellationToken ct = default) => ValueTask.FromResult(new AuditVerification(true, Events.Count, null));
    public ValueTask<IReadOnlyList<RecordedAuditEvent>> GetTraceAsync(string tenant, string traceId, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<RecordedAuditEvent>>([]);
    public ValueTask<IReadOnlyList<RecordedAuditEvent>> GetRecentAsync(string tenant, int take, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<RecordedAuditEvent>>([]);
}

internal static class Agents
{
    public static AgentRecord Make(string id = "ops.calendario", string tenant = "personale", string? reportsTo = "mgr.operations",
        AgentState state = AgentState.Active, string[]? allowed = null, string[]? approval = null, string[]? denied = null,
        long? budget = null, string[]? lateral = null, string level = "operativo") =>
        new(new AgentIdentity(id, tenant), level, reportsTo, state, allowed ?? [], approval ?? [], denied ?? ["*"], budget, lateral ?? [], false, TimeSpan.FromMinutes(10), 20);

    public static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
