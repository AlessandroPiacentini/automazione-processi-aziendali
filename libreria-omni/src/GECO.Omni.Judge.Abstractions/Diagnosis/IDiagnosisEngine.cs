namespace GECO.Omni.Judge;

/// <summary>Porta per la root cause analysis. Implementazione agentica in Judge.Diagnosis.</summary>
public interface IDiagnosisEngine
{
    /// <summary>
    /// Indaga sul verdetto (tipicamente negativo) e produce una diagnosi strutturata, insieme alle
    /// evidenze raccolte durante l'investigazione (da persistere nel CaseFile se <see cref="JudgmentContext.CaseId"/>
    /// è presente).
    /// </summary>
    Task<DiagnosisResult> DiagnoseAsync(Verdict verdict, JudgmentContext context, CancellationToken ct = default);
}
