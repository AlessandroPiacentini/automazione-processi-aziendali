using System.Text.RegularExpressions;
using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Judges.Heuristics;

/// <summary>
/// Valuta <c>heuristic:regex:&lt;pattern&gt;</c>: se il pattern trova corrispondenza nel
/// <see cref="Evidence.Content"/> di una o più evidenze, il criterio fallisce.
/// </summary>
internal sealed class RegexEvaluator : IHeuristicEvaluator
{
    private readonly string _pattern;
    private readonly Regex _regex;

    public RegexEvaluator(string pattern)
    {
        _pattern = pattern;
        try
        {
            _regex = new Regex(pattern, RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));
        }
        catch (ArgumentException ex)
        {
            throw new JudgeOperationException($"Pattern regex euristico non valido: '{pattern}'.", ex);
        }
    }

    public HeuristicEvaluationResult Evaluate(IReadOnlyList<Evidence> evidence)
    {
        var matches = evidence.Where(e => _regex.IsMatch(e.Content)).ToList();

        if (matches.Count > 0)
        {
            return new HeuristicEvaluationResult(
                VerdictOutcome.Fail,
                $"Il pattern '{_pattern}' trova corrispondenza in {matches.Count} evidenza/e.",
                [.. matches.Select(m => new EvidenceRef(m.EvidenceId))]);
        }

        return new HeuristicEvaluationResult(
            VerdictOutcome.Pass, $"Nessuna corrispondenza per il pattern '{_pattern}'.", []);
    }
}
