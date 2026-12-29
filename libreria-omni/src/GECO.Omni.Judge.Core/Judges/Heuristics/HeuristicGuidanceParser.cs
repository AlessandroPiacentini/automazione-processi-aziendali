namespace GECO.Omni.Judge.Core.Judges.Heuristics;

/// <summary>
/// Riconosce e interpreta la convenzione <c>heuristic:</c> nel campo <c>Guidance</c> di un
/// <see cref="RubricCriterion"/>: <c>heuristic:regex:&lt;pattern&gt;</c>,
/// <c>heuristic:threshold:&lt;metrica&gt;&lt;op&gt;&lt;valore&gt;</c>, <c>heuristic:exitcode:&lt;n&gt;</c>.
/// </summary>
internal static class HeuristicGuidanceParser
{
    private const string Prefix = "heuristic:";

    /// <summary>True se <paramref name="guidance"/> usa la convenzione euristica (a prescindere dalla validità del sotto-tipo).</summary>
    public static bool IsHeuristic(string guidance) => guidance.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// Analizza la guidance e restituisce l'evaluator corrispondente.
    /// </summary>
    /// <exception cref="JudgeOperationException">Prefisso <c>heuristic:</c> presente ma sotto-tipo non riconosciuto o malformato.</exception>
    public static IHeuristicEvaluator Parse(string guidance)
    {
        var rest = guidance[Prefix.Length..];

        if (rest.StartsWith("regex:", StringComparison.Ordinal))
            return new RegexEvaluator(rest["regex:".Length..]);

        if (rest.StartsWith("threshold:", StringComparison.Ordinal))
            return ThresholdEvaluator.Parse(rest["threshold:".Length..]);

        if (rest.StartsWith("exitcode:", StringComparison.Ordinal))
            return ExitCodeEvaluator.Parse(rest["exitcode:".Length..]);

        throw new JudgeOperationException(
            $"Guidance euristica non riconosciuta: '{guidance}'. Sotto-tipi supportati: regex, threshold, exitcode.");
    }
}
