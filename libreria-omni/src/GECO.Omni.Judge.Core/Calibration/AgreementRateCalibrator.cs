using GECO.Omni.Judge;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Judge.Core.Calibration;

/// <summary>
/// Implementazione di default di <see cref="IAgreementRateCalibrator"/>: legge lo storico
/// feedback da <see cref="IVerdictStore"/> (opzionale — se assente, no-op, coerente con
/// <c>ICaseFileStore?</c> in <see cref="JudgeService"/>). L'agreement rate pesa
/// <see cref="VerdictFeedback.Agree"/> = 1, <see cref="VerdictFeedback.PartiallyAgree"/> = 0.5,
/// <see cref="VerdictFeedback.Disagree"/> = 0.
/// </summary>
internal sealed class AgreementRateCalibrator(IOptions<JudgeCoreOptions> options, IVerdictStore? verdictStore = null)
    : IAgreementRateCalibrator
{
    public async Task<VerdictCalibration?> ComputeAsync(
        string tenantId, string judgeId, string rubricId, CancellationToken ct = default)
    {
        if (verdictStore is null)
            return null;

        var calibrationOptions = options.Value.Calibration;
        var history = await verdictStore.GetFeedbackHistoryAsync(
            tenantId, judgeId, rubricId, calibrationOptions.FeedbackWindow, ct);

        if (history.Count == 0)
            return null;

        var rubricRate = Clamp(FeedbackRateCalculator.ComputeRate(history), calibrationOptions);

        var criterionRates = history
            .Where(f => f.CriterionId is not null)
            .GroupBy(f => f.CriterionId!)
            .Where(g => g.Count() >= calibrationOptions.MinCriterionFeedbackCount)
            .ToDictionary(g => g.Key, g => Clamp(FeedbackRateCalculator.ComputeRate(g), calibrationOptions));

        return new VerdictCalibration(rubricRate, criterionRates);
    }

    private static double Clamp(double rate, CalibrationOptions options) =>
        Math.Clamp(rate, options.MinRate, options.MaxRate);
}
