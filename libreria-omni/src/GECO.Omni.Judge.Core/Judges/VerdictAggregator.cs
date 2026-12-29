using GECO.Omni.Judge;
using GECO.Omni.Judge.Core.Judges.Schema;

namespace GECO.Omni.Judge.Core.Judges;

/// <summary>
/// Aggrega i findings per-criterio in un esito e punteggio complessivi: media pesata sui criteri
/// foglia (secondo <see cref="RubricCriterion.Weight"/>, a prescindere dal livello di annidamento —
/// nessun roll-up gerarchico per categoria) e regola di gating. Condiviso da <c>LlmVerdictMapper</c>,
/// <c>HeuristicJudge</c> e dalla fusione di findings misti in <c>JudgeStep</c>.
/// </summary>
internal static class VerdictAggregator
{
    public static (VerdictOutcome Outcome, double OverallScore, double Confidence) Aggregate(
        Rubric rubric, IReadOnlyList<CriterionFinding> findings)
    {
        var leaves = VerdictSchemaGenerator.CollectLeaves(rubric);
        var findingsByCriterion = findings.ToDictionary(f => f.CriterionId);

        double weightedScoreSum = 0, weightedConfidenceSum = 0, totalWeight = 0;
        var gatingFailed = false;

        foreach (var leaf in leaves)
        {
            if (!findingsByCriterion.TryGetValue(leaf.CriterionId, out var finding))
                continue;

            weightedScoreSum += finding.Score * leaf.Weight;
            weightedConfidenceSum += finding.Confidence * leaf.Weight;
            totalWeight += leaf.Weight;

            if (leaf.Gating && finding.Outcome == VerdictOutcome.Fail)
                gatingFailed = true;
        }

        var overallScore = totalWeight > 0 ? weightedScoreSum / totalWeight : 0;
        var overallConfidence = totalWeight > 0 ? weightedConfidenceSum / totalWeight : 0;
        var outcome = ComputeOutcome(gatingFailed, findings);

        return (outcome, overallScore, overallConfidence);
    }

    private static VerdictOutcome ComputeOutcome(bool gatingFailed, IReadOnlyList<CriterionFinding> findings)
    {
        if (gatingFailed)
            return VerdictOutcome.Fail;

        if (findings.Count == 0)
            return VerdictOutcome.Inconclusive;

        if (findings.Any(f => f.Outcome == VerdictOutcome.Inconclusive))
            return VerdictOutcome.Inconclusive;

        if (findings.All(f => f.Outcome == VerdictOutcome.Pass))
            return VerdictOutcome.Pass;

        if (findings.All(f => f.Outcome == VerdictOutcome.Fail))
            return VerdictOutcome.Fail;

        return VerdictOutcome.Partial;
    }
}
