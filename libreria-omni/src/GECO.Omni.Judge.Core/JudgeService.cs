using System.Diagnostics;
using GECO.Omni.Judge;
using GECO.Omni.Judge.Core.Diagnostics;
using GECO.Omni.Judge.Core.Pipelines;

namespace GECO.Omni.Judge.Core;

/// <summary>
/// Implementazione di default di <see cref="IJudgeService"/>: un thin facade che delega tutta
/// la logica di giudizio one-shot a <see cref="JudgmentPipeline"/>. Le API a caso persistente
/// delegano a <see cref="ICaseFileStore"/>, se registrato.
/// </summary>
internal sealed class JudgeService(
    JudgmentPipeline pipeline,
    ICaseFileStore? caseFileStore = null,
    IVerdictStore? verdictStore = null,
    IJudgeAuditLog? auditLog = null, TimeProvider? time = null) : IJudgeService
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <inheritdoc/>
    public async Task<JudgmentResult> JudgeAsync(JudgmentRequest request, CancellationToken ct = default)
    {
        using var activity = JudgeCoreActivitySource.Instance.StartActivity("judge.pipeline");
        activity?.SetTag("tenant", request.TenantId);
        activity?.SetTag("rubricId", request.RubricId);

        var stopwatch = Stopwatch.StartNew();
        var context = new JudgmentPipelineContext { Request = request };

        await pipeline.ExecuteAsync(context, ct);
        stopwatch.Stop();

        if (context.Verdict is null)
        {
            throw new JudgeOperationException(
                $"La pipeline di giudizio si è conclusa senza produrre un verdetto per il tenant '{request.TenantId}'.");
        }

        var policy = new PolicyOutcome(
            context.Decisions,
            WasGated: context.Decisions.Any(d => d.Action == PolicyAction.Gate),
            EscalatedToHuman: context.Decisions.Any(d => d.Action == PolicyAction.EscalateHuman));

        RecordTelemetry(activity, context, policy, stopwatch.Elapsed.TotalMilliseconds);

        return new JudgmentResult(context.Verdict, context.Diagnosis, policy);
    }

    private static void RecordTelemetry(
        Activity? activity, JudgmentPipelineContext context, PolicyOutcome policy, double elapsedMs)
    {
        var outcome = context.Verdict!.Outcome.ToString();
        var judgeKind = context.Verdict.Judge.Kind;

        activity?.SetTag("outcome", outcome);
        activity?.SetTag("judgeKind", judgeKind);

        JudgeCoreMetrics.VerdictsByOutcome.Add(1,
            new KeyValuePair<string, object?>("outcome", outcome),
            new KeyValuePair<string, object?>("rubricId", context.Request.RubricId),
            new KeyValuePair<string, object?>("judgeKind", judgeKind));

        JudgeCoreMetrics.JudgmentDurationMs.Record(elapsedMs,
            new KeyValuePair<string, object?>("rubricId", context.Request.RubricId));

        var evidenceTokens = context.Evidence.Sum(e => (long)e.TokenEstimate);
        JudgeCoreMetrics.EvidenceTokens.Record(evidenceTokens,
            new KeyValuePair<string, object?>("rubricId", context.Request.RubricId));

        foreach (var decision in policy.Decisions)
        {
            JudgeCoreMetrics.PolicyActions.Add(1,
                new KeyValuePair<string, object?>("action", decision.Action.ToString()),
                new KeyValuePair<string, object?>("rubricId", context.Request.RubricId));
        }
    }

    /// <inheritdoc/>
    public Task<string> OpenCaseAsync(string tenantId, JudgmentSubject subject, string rubricId, CancellationToken ct = default)
        => RequireCaseFileStore().CreateAsync(tenantId, subject, rubricId, ct);

    /// <inheritdoc/>
    public Task AppendEvidenceAsync(string tenantId, string caseId, IReadOnlyList<Evidence> evidence, CancellationToken ct = default)
        => RequireCaseFileStore().AppendEvidenceAsync(tenantId, caseId, evidence, ct);

    /// <inheritdoc/>
    public async Task<JudgmentResult> AdjudicateCaseAsync(string tenantId, string caseId, CancellationToken ct = default)
    {
        var store = RequireCaseFileStore();
        var caseFile = await store.GetAsync(tenantId, caseId, ct)
            ?? throw new JudgeOperationException($"Caso '{caseId}' non trovato per il tenant '{tenantId}'.");

        var request = new JudgmentRequest(
            tenantId, caseFile.Subject, caseFile.RubricId,
            InlineEvidence: caseFile.Evidence, CaseId: caseId);

        return await JudgeAsync(request, ct);
    }

    /// <inheritdoc/>
    public async Task RecordFeedbackAsync(
        string tenantId, string verdictId, VerdictFeedback feedback, string? criterionId = null, CancellationToken ct = default)
    {
        await RequireVerdictStore().RecordFeedbackAsync(tenantId, verdictId, feedback, criterionId, ct);

        if (auditLog is not null)
        {
            await auditLog.RecordPolicyActionAsync(new JudgeAuditEntry(
                _time.GetUtcNow(), tenantId, "feedback.recorded",
                VerdictId: verdictId, Detail: criterionId is null ? feedback.ToString() : $"{feedback} (criterio {criterionId})"),
                ct);
        }
    }

    private ICaseFileStore RequireCaseFileStore() => caseFileStore
        ?? throw new NotSupportedException(
            "Nessun ICaseFileStore registrato. Registrare un backend di storage (es. AddSqliteJudgeStore()) " +
            "per usare le API a caso persistente (OpenCaseAsync/AppendEvidenceAsync/AdjudicateCaseAsync).");

    private IVerdictStore RequireVerdictStore() => verdictStore
        ?? throw new NotSupportedException(
            "Nessun IVerdictStore registrato. Registrare un backend di storage (es. AddSqliteJudgeStore()) " +
            "per usare RecordFeedbackAsync.");
}
