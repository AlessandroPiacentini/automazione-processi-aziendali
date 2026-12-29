using GECO.Omni.Judge;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Judge.Core.Calibration;

/// <summary>
/// Implementazione di default di <see cref="ICalibrationReport"/>: legge lo stesso storico feedback
/// (<see cref="IVerdictStore.GetFeedbackHistoryAsync"/>) usato da <see cref="AgreementRateCalibrator"/>,
/// ma espone i rate grezzi (non clampati) a scopo puramente informativo.
/// </summary>
public sealed class CalibrationReport(IOptions<JudgeCoreOptions> options, IVerdictStore? verdictStore = null)
    : ICalibrationReport
{
    /// <inheritdoc/>
    public async Task<CalibrationSummary> GetSummaryAsync(
        string tenantId, string judgeId, string rubricId, CancellationToken ct = default)
    {
        if (verdictStore is null)
            return Empty(tenantId, judgeId, rubricId);

        var history = await verdictStore.GetFeedbackHistoryAsync(
            tenantId, judgeId, rubricId, options.Value.Calibration.FeedbackWindow, ct);

        if (history.Count == 0)
            return Empty(tenantId, judgeId, rubricId);

        var perCriterion = history
            .Where(f => f.CriterionId is not null)
            .GroupBy(f => f.CriterionId!)
            .Select(g => new CriterionCalibrationSummary(g.Key, g.Count(), FeedbackRateCalculator.ComputeRate(g)))
            .ToList();

        return new CalibrationSummary(
            tenantId, judgeId, rubricId, history.Count, FeedbackRateCalculator.ComputeRate(history), perCriterion);
    }

    private static CalibrationSummary Empty(string tenantId, string judgeId, string rubricId) =>
        new(tenantId, judgeId, rubricId, 0, null, []);
}
