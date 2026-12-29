namespace GECO.Omni.Judge;

/// <summary>Esito completo di un giudizio: verdetto, diagnosi opzionale e decisione di policy.</summary>
/// <param name="Verdict">Verdetto emesso.</param>
/// <param name="Diagnosis">Diagnosi di root cause, se richiesta o decisa da una policy.</param>
/// <param name="Policy">Cosa è stato deciso di fare col verdetto.</param>
public sealed record JudgmentResult(
    Verdict Verdict,
    Diagnosis? Diagnosis,
    PolicyOutcome Policy);
