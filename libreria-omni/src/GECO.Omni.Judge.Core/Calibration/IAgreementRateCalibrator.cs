namespace GECO.Omni.Judge.Core.Calibration;

/// <summary>
/// Calcola gli agreement rate usati da <c>CalibrationStep</c> per correggere <c>Confidence</c>
/// (§E13). Un'unica query per verdetto (non una per criterio): <see cref="ComputeAsync"/>
/// restituisce sia il rate di rubrica sia quello per-criterio (solo per i criteri con storico
/// sufficiente) in un solo giro. Restituisce null quando non c'è storico — la calibrazione è no-op.
/// </summary>
internal interface IAgreementRateCalibrator
{
    Task<VerdictCalibration?> ComputeAsync(
        string tenantId, string judgeId, string rubricId, CancellationToken ct = default);
}

/// <summary>
/// Esito del calcolo di calibrazione per un (judge, rubrica): rate complessivo di rubrica e,
/// dove i dati sono sufficienti, un rate più specifico per singolo criterio (§E13 AC3).
/// </summary>
/// <param name="RubricRate">Agreement rate complessivo sulla finestra mobile di feedback.</param>
/// <param name="CriterionRates">Agreement rate per i soli criteri con almeno <c>MinCriterionFeedbackCount</c> feedback.</param>
internal sealed record VerdictCalibration(double RubricRate, IReadOnlyDictionary<string, double> CriterionRates)
{
    /// <summary>Rate da applicare al criterio indicato: specifico se disponibile, altrimenti quello di rubrica.</summary>
    public double RateFor(string criterionId) => CriterionRates.GetValueOrDefault(criterionId, RubricRate);
}
