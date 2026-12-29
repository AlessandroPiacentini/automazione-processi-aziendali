using GECO.Omni.Judge;
using GECO.Omni.Judge.Core.Calibration;

namespace GECO.Omni.Judge.Core.Pipelines.Steps;

/// <summary>
/// Step 8 (§6.1): corregge <see cref="Verdict.Confidence"/> con l'agreement rate di rubrica e
/// ogni <see cref="CriterionFinding.Confidence"/> col rate specifico del criterio, quando lo
/// storico è sufficiente (fallback al rate di rubrica altrimenti — §E13 AC3). No-op senza storico
/// (nessun <see cref="IVerdictStore"/> registrato, o zero feedback per questo judge/rubrica).
/// </summary>
internal sealed class CalibrationStep(IAgreementRateCalibrator calibrator) : IJudgmentPipelineStep
{
    public async Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct)
    {
        if (context.Verdict is null)
            return;

        var verdict = context.Verdict;
        var calibration = await calibrator.ComputeAsync(verdict.TenantId, verdict.Judge.JudgeId, verdict.RubricId, ct);
        if (calibration is null)
            return;

        var correctedFindings = verdict.Findings
            .Select(f => f with { Confidence = Clamp(f.Confidence * calibration.RateFor(f.CriterionId)) })
            .ToList();

        context.Verdict = verdict with
        {
            Findings = correctedFindings,
            Confidence = Clamp(verdict.Confidence * calibration.RubricRate),
        };
    }

    private static double Clamp(double value) => Math.Clamp(value, 0.0, 1.0);
}
