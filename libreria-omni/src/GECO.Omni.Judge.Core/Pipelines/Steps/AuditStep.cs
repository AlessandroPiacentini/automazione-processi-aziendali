using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Pipelines.Steps;

/// <summary>
/// Step opt-in: registra l'emissione del verdetto e ogni decisione di policy su
/// <see cref="IJudgeAuditLog"/>, se registrato. No-op altrimenti (stesso pattern di
/// <see cref="StorageStep"/>).
/// </summary>
internal sealed class AuditStep(IJudgeAuditLog? auditLog = null, TimeProvider? time = null) : IJudgmentPipelineStep
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct)
    {
        if (auditLog is null || context.Verdict is null)
            return;

        var verdict = context.Verdict;

        await auditLog.RecordJudgmentAsync(new JudgeAuditEntry(
            _time.GetUtcNow(), context.Request.TenantId, "judgment",
            VerdictId: verdict.VerdictId, CaseId: verdict.CaseId, SubjectId: context.Request.Subject.SubjectId), ct);

        foreach (var decision in context.Decisions)
        {
            await auditLog.RecordPolicyActionAsync(new JudgeAuditEntry(
                _time.GetUtcNow(), context.Request.TenantId, $"policy.{ToAuditOperation(decision.Action)}",
                VerdictId: verdict.VerdictId, CaseId: verdict.CaseId, SubjectId: context.Request.Subject.SubjectId,
                Detail: decision.Reason), ct);
        }
    }

    private static string ToAuditOperation(PolicyAction action) => action switch
    {
        PolicyAction.EscalateHuman => "escalate-human",
        PolicyAction.ReportOnly => "report-only",
        _ => action.ToString().ToLowerInvariant()
    };
}
