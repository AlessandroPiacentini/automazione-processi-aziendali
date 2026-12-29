using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Pipelines.Steps;

/// <summary>
/// Step opt-in: persiste il verdetto (e l'eventuale diagnosi) tramite <see cref="IVerdictStore"/>,
/// se un backend di storage è registrato (es. <c>AddSqliteJudgeStore()</c>). No-op altrimenti —
/// stesso pattern di <c>ICaseFileStore?</c> in <c>JudgeService</c>: nessuna eccezione se il subsistema
/// gira senza persistenza (es. demo/test in-memory).
/// </summary>
internal sealed class StorageStep(IVerdictStore? verdictStore = null) : IJudgmentPipelineStep
{
    public async Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct)
    {
        if (verdictStore is null || context.Verdict is null)
            return;

        await verdictStore.SaveAsync(context.Verdict, ct);

        if (context.Diagnosis is not null)
            await verdictStore.SaveDiagnosisAsync(context.Request.TenantId, context.Diagnosis, ct);
    }
}
