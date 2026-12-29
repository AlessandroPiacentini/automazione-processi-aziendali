using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Pipelines.Steps;

/// <summary>
/// Step opt-in: se <see cref="JudgmentRequest.RequestDiagnosis"/> è impostato o una
/// <see cref="IJudgePolicy"/> ha già deciso <see cref="PolicyAction.Diagnose"/> (in
/// <see cref="JudgmentPipelineContext.Decisions"/>, popolate da <c>PolicyStep</c> — eseguito
/// prima di questo step), invoca <see cref="IDiagnosisEngine"/> (se registrato). Le evidenze
/// raccolte durante l'investigazione vengono appese al caso persistente, se
/// <see cref="JudgmentRequest.CaseId"/> è presente e un <see cref="ICaseFileStore"/> è registrato.
/// No-op se nessun motore di diagnosi è registrato (stesso pattern di <see cref="StorageStep"/>).
/// </summary>
internal sealed class DiagnosisStep(IDiagnosisEngine? diagnosisEngine = null, ICaseFileStore? caseFileStore = null)
    : IJudgmentPipelineStep
{
    public async Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct)
    {
        if (diagnosisEngine is null || context.Verdict is null || context.Rubric is null)
            return;

        var shouldDiagnose = context.Request.RequestDiagnosis
            || context.Decisions.Any(d => d.Action == PolicyAction.Diagnose);

        if (!shouldDiagnose)
            return;

        var judgmentContext = new JudgmentContext(
            context.Request.TenantId, context.Request.Subject, context.Rubric, context.Evidence,
            context.Request.Metadata, context.Request.CaseId);

        var result = await diagnosisEngine.DiagnoseAsync(context.Verdict, judgmentContext, ct);
        context.Diagnosis = result.Diagnosis;

        if (context.Request.CaseId is not null && caseFileStore is not null && result.InvestigationEvidence.Count > 0)
        {
            await caseFileStore.AppendEvidenceAsync(
                context.Request.TenantId, context.Request.CaseId, result.InvestigationEvidence, ct);
        }
    }
}
