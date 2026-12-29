namespace GECO.Omni.Judge;

/// <summary>Porta di sola lettura per interrogare lo stato della calibrazione della confidenza (§E13 AC4).</summary>
public interface ICalibrationReport
{
    /// <summary>Restituisce il riepilogo di calibrazione per un (tenant, judge, rubrica).</summary>
    Task<CalibrationSummary> GetSummaryAsync(
        string tenantId, string judgeId, string rubricId, CancellationToken ct = default);
}

/// <summary>Riepilogo di calibrazione per un (judge, rubrica): agreement rate complessivo e per criterio.</summary>
/// <param name="TenantId">Tenant proprietario.</param>
/// <param name="JudgeId">Judge a cui il riepilogo si riferisce.</param>
/// <param name="RubricId">Rubrica a cui il riepilogo si riferisce.</param>
/// <param name="FeedbackCount">Numero di voci di feedback considerate (finestra mobile).</param>
/// <param name="AgreementRate">
/// Agreement rate complessivo in [0,1], null se non c'è ancora storico sufficiente (calibrazione no-op).
/// </param>
/// <param name="PerCriterion">Agreement rate per singolo criterio, per i criteri che hanno ricevuto almeno un feedback.</param>
public sealed record CalibrationSummary(
    string TenantId,
    string JudgeId,
    string RubricId,
    int FeedbackCount,
    double? AgreementRate,
    IReadOnlyList<CriterionCalibrationSummary> PerCriterion);

/// <summary>Agreement rate per un singolo criterio.</summary>
/// <param name="CriterionId">Identificativo del criterio.</param>
/// <param name="FeedbackCount">Numero di voci di feedback per questo criterio.</param>
/// <param name="AgreementRate">Agreement rate in [0,1] per questo criterio.</param>
public sealed record CriterionCalibrationSummary(string CriterionId, int FeedbackCount, double AgreementRate);
