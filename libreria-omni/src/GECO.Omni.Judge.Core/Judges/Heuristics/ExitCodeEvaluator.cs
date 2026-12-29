using System.Globalization;
using System.Text.Json;
using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Judges.Heuristics;

/// <summary>
/// Valuta <c>heuristic:exitcode:&lt;n&gt;</c>: cerca la proprietà <c>exitCode</c> in
/// <see cref="Evidence.StructuredContent"/> di ogni evidenza; se un'evidenza riporta un exit code
/// diverso da <c>&lt;n&gt;</c>, il criterio fallisce.
/// </summary>
internal sealed class ExitCodeEvaluator : IHeuristicEvaluator
{
    private readonly int _expectedExitCode;

    private ExitCodeEvaluator(int expectedExitCode) => _expectedExitCode = expectedExitCode;

    public static ExitCodeEvaluator Parse(string expression)
    {
        if (!int.TryParse(expression, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
            throw new JudgeOperationException($"Exit code euristico non valido: '{expression}'.");

        return new ExitCodeEvaluator(code);
    }

    public HeuristicEvaluationResult Evaluate(IReadOnlyList<Evidence> evidence)
    {
        var mismatches = new List<Evidence>();

        foreach (var e in evidence)
        {
            if (e.StructuredContent is not { ValueKind: JsonValueKind.Object } content)
                continue;

            if (!content.TryGetProperty("exitCode", out var prop) || prop.ValueKind != JsonValueKind.Number)
                continue;

            if (prop.GetInt32() != _expectedExitCode)
                mismatches.Add(e);
        }

        if (mismatches.Count > 0)
        {
            return new HeuristicEvaluationResult(
                VerdictOutcome.Fail,
                $"Exit code atteso {_expectedExitCode}, diverso in {mismatches.Count} evidenza/e.",
                [.. mismatches.Select(m => new EvidenceRef(m.EvidenceId))]);
        }

        return new HeuristicEvaluationResult(
            VerdictOutcome.Pass, $"Tutti gli exit code riportati corrispondono a {_expectedExitCode}.", []);
    }
}
