using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Judges.Heuristics;

/// <summary>Valuta un criterio machine-checkable (regex, soglia, exit code) senza LLM.</summary>
internal interface IHeuristicEvaluator
{
    /// <summary>Valuta il criterio sulle evidenze raccolte, senza normalizzazione di scala (esito binario).</summary>
    HeuristicEvaluationResult Evaluate(IReadOnlyList<Evidence> evidence);
}

/// <summary>Esito di una valutazione euristica: sempre <see cref="VerdictOutcome.Pass"/> o <see cref="VerdictOutcome.Fail"/>.</summary>
/// <param name="Outcome">Esito della valutazione.</param>
/// <param name="Rationale">Motivazione testuale.</param>
/// <param name="Citations">Evidenze che hanno determinato l'esito (vuoto se Pass).</param>
internal sealed record HeuristicEvaluationResult(
    VerdictOutcome Outcome,
    string Rationale,
    IReadOnlyList<EvidenceRef> Citations);
