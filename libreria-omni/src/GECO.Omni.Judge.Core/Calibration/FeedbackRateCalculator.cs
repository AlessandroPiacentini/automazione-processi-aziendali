using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Calibration;

/// <summary>
/// Calcola l'agreement rate grezzo (non clampato) da una collezione di <see cref="FeedbackRecord"/>.
/// Pesi: <see cref="VerdictFeedback.Agree"/> = 1, <see cref="VerdictFeedback.PartiallyAgree"/> = 0.5,
/// <see cref="VerdictFeedback.Disagree"/> = 0. Condiviso tra <see cref="AgreementRateCalibrator"/>
/// (che poi clampa il risultato) e <c>CalibrationReport</c> (che lo espone così com'è).
/// </summary>
internal static class FeedbackRateCalculator
{
    public static double ComputeRate(IEnumerable<FeedbackRecord> records) =>
        records.Average(r => r.Feedback switch
        {
            VerdictFeedback.Agree => 1.0,
            VerdictFeedback.PartiallyAgree => 0.5,
            VerdictFeedback.Disagree => 0.0,
            _ => 0.5,
        });
}
