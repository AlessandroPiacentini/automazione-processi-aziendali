using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Pipelines.Steps;

/// <summary>
/// Se la richiesta proviene da un caso persistente (<see cref="JudgmentRequest.CaseId"/>), timbra
/// <see cref="Verdict.CaseId"/> sul verdetto appena prodotto da <c>JudgeStep</c>. Necessario perché
/// <c>ICaseFileStore</c> deriva <c>CaseFile.VerdictIds</c> interrogando <c>verdicts.case_id</c> al
/// momento della lettura (nessuna colonna denormalizzata sul caso) — senza questo timbro un
/// verdetto emesso da <see cref="IJudgeService.AdjudicateCaseAsync"/> non risulterebbe mai collegato
/// al proprio caso.
/// </summary>
internal sealed class CaseCorrelationStep : IJudgmentPipelineStep
{
    public Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct)
    {
        if (context.Request.CaseId is not null && context.Verdict is not null)
            context.Verdict = context.Verdict with { CaseId = context.Request.CaseId };

        return Task.CompletedTask;
    }
}
