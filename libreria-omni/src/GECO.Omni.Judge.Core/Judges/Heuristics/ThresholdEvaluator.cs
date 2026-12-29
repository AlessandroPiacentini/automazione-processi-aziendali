using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Judges.Heuristics;

/// <summary>
/// Valuta <c>heuristic:threshold:&lt;metrica&gt;&lt;op&gt;&lt;valore&gt;</c> (es. <c>cpu_usage&gt;90</c>):
/// cerca la proprietà <c>&lt;metrica&gt;</c> in <see cref="Evidence.StructuredContent"/> di ogni
/// evidenza; se il confronto è soddisfatto per almeno un'evidenza, il criterio fallisce.
/// </summary>
internal sealed partial class ThresholdEvaluator : IHeuristicEvaluator
{
    private readonly string _metric;
    private readonly string _op;
    private readonly double _threshold;

    private ThresholdEvaluator(string metric, string op, double threshold)
    {
        _metric = metric;
        _op = op;
        _threshold = threshold;
    }

    public static ThresholdEvaluator Parse(string expression)
    {
        var match = ExpressionPattern().Match(expression);
        if (!match.Success)
        {
            throw new JudgeOperationException(
                $"Espressione threshold euristica non valida: '{expression}'. Formato atteso: <metrica><op><valore>.");
        }

        var value = double.Parse(match.Groups["value"].Value, CultureInfo.InvariantCulture);
        return new ThresholdEvaluator(match.Groups["metric"].Value, match.Groups["op"].Value, value);
    }

    public HeuristicEvaluationResult Evaluate(IReadOnlyList<Evidence> evidence)
    {
        var breaches = new List<Evidence>();

        foreach (var e in evidence)
        {
            if (e.StructuredContent is not { ValueKind: JsonValueKind.Object } content)
                continue;

            if (!content.TryGetProperty(_metric, out var prop) || prop.ValueKind != JsonValueKind.Number)
                continue;

            if (Compare(prop.GetDouble(), _op, _threshold))
                breaches.Add(e);
        }

        if (breaches.Count > 0)
        {
            return new HeuristicEvaluationResult(
                VerdictOutcome.Fail,
                $"La metrica '{_metric}' {_op} {_threshold.ToString(CultureInfo.InvariantCulture)} è verificata in {breaches.Count} evidenza/e.",
                [.. breaches.Select(b => new EvidenceRef(b.EvidenceId))]);
        }

        return new HeuristicEvaluationResult(
            VerdictOutcome.Pass,
            $"Nessuna evidenza soddisfa '{_metric}{_op}{_threshold.ToString(CultureInfo.InvariantCulture)}'.",
            []);
    }

    private static bool Compare(double actual, string op, double threshold) => op switch
    {
        ">" => actual > threshold,
        "<" => actual < threshold,
        ">=" => actual >= threshold,
        "<=" => actual <= threshold,
        "==" => actual == threshold,
        "!=" => actual != threshold,
        _ => throw new JudgeOperationException($"Operatore threshold euristico non riconosciuto: '{op}'."),
    };

    [GeneratedRegex(@"^(?<metric>[A-Za-z0-9_.]+)(?<op>>=|<=|==|!=|>|<)(?<value>-?\d+(?:\.\d+)?)$")]
    private static partial Regex ExpressionPattern();
}
