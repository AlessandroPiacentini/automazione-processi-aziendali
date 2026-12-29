namespace GECO.Omni.Judge;

/// <summary>
/// Normalizza un punteggio grezzo, espresso nella scala nativa di un <see cref="RubricCriterion"/>,
/// in un punteggio in [0,1] confrontabile fra criteri con scale diverse. Usato da Judge.Core
/// (mapping del verdetto LLM) e da Judge.Panel (aggregazione multi-judge).
/// </summary>
public static class ScaleNormalizer
{
    /// <summary>
    /// Normalizza <paramref name="rawValue"/> nella scala indicata. Il risultato è sempre
    /// clampato in [0,1], anche per valori grezzi fuori dal range nativo della scala.
    /// </summary>
    /// <param name="scale">Scala nativa del valore grezzo.</param>
    /// <param name="rawValue">
    /// Valore grezzo: 0/1 per <see cref="CriterionScale.Binary"/>, 1-5 per <see cref="CriterionScale.Likert5"/>,
    /// 0-100 per <see cref="CriterionScale.Score0To100"/>, indice ordinale di <see cref="EvidenceSeverity"/>
    /// (0=Info..3=Critical) per <see cref="CriterionScale.Severity"/>.
    /// </param>
    public static double Normalize(CriterionScale scale, double rawValue) => scale switch
    {
        CriterionScale.Binary => Math.Clamp(rawValue, 0.0, 1.0),
        CriterionScale.Likert5 => Math.Clamp((rawValue - 1.0) / 4.0, 0.0, 1.0),
        CriterionScale.Score0To100 => Math.Clamp(rawValue / 100.0, 0.0, 1.0),
        // Severità: Info (migliore) -> 1.0, Critical (peggiore) -> 0.0.
        CriterionScale.Severity => Math.Clamp(1.0 - (rawValue / 3.0), 0.0, 1.0),
        _ => throw new ArgumentOutOfRangeException(nameof(scale), scale, "Scala criterio non riconosciuta.")
    };

    /// <summary>Scorciatoia per normalizzare direttamente una <see cref="EvidenceSeverity"/>.</summary>
    public static double NormalizeSeverity(EvidenceSeverity severity) =>
        Normalize(CriterionScale.Severity, (double)severity);
}
