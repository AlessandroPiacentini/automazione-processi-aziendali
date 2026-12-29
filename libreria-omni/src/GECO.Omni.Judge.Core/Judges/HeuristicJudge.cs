using GECO.Omni.Judge;
using GECO.Omni.Judge.Core.Judges.Heuristics;
using GECO.Omni.Judge.Core.Judges.Schema;

namespace GECO.Omni.Judge.Core.Judges;

/// <summary>
/// Judge sempre presente in Core: valuta i criteri con <c>Guidance</c> a convenzione
/// <c>heuristic:</c> (regex, soglia, exit code) senza alcuna chiamata LLM — riduce costo e latenza
/// per i criteri machine-checkable (§7). Ogni criterio valutato da questo judge deve avere una
/// guidance euristica valida: è responsabilità del chiamante (<c>JudgeStep</c>) passare solo i
/// criteri già filtrati con <see cref="HeuristicGuidanceParser.IsHeuristic"/>.
/// </summary>
internal sealed class HeuristicJudge : IHeuristicJudge
{
    private readonly TimeProvider _time;

    /// <summary>Crea l'oggetto sull'orologio dato (default: quello di sistema).</summary>
    public HeuristicJudge(TimeProvider? time = null) { _time = time ?? TimeProvider.System; }

    public JudgeIdentity Identity => new("heuristic:rules", "heuristic");

    public Task<Verdict> JudgeAsync(JudgmentContext context, CancellationToken ct = default)
    {
        var leaves = VerdictSchemaGenerator.CollectLeaves(context.Rubric);
        var findings = new List<CriterionFinding>(leaves.Count);

        foreach (var leaf in leaves)
        {
            var evaluator = HeuristicGuidanceParser.Parse(leaf.Guidance);
            var result = evaluator.Evaluate(context.Evidence);

            var severity = result.Outcome == VerdictOutcome.Pass
                ? EvidenceSeverity.Info
                : HighestCitedSeverity(context.Evidence, result.Citations);

            findings.Add(new CriterionFinding(
                leaf.CriterionId,
                result.Outcome,
                Score: result.Outcome == VerdictOutcome.Pass ? 1.0 : 0.0,
                Confidence: 1.0, // deterministico: nessuna incertezza da calibrare
                severity,
                result.Rationale,
                result.Citations));
        }

        var (outcome, overallScore, overallConfidence) = VerdictAggregator.Aggregate(context.Rubric, findings);

        var verdict = new Verdict(
            VerdictId: Guid.NewGuid().ToString("N"),
            TenantId: context.TenantId,
            Subject: context.Subject,
            RubricId: context.Rubric.RubricId,
            RubricVersion: context.Rubric.Version,
            Outcome: outcome,
            OverallScore: overallScore,
            Confidence: overallConfidence,
            Findings: findings,
            Summary: BuildSummary(findings),
            Judge: Identity,
            IssuedAt: _time.GetUtcNow());

        return Task.FromResult(verdict);
    }

    private static string BuildSummary(IReadOnlyList<CriterionFinding> findings)
    {
        var failing = findings.Where(f => f.Outcome != VerdictOutcome.Pass).Select(f => f.CriterionId).ToList();
        return failing.Count == 0
            ? "Tutti i criteri euristici sono soddisfatti."
            : $"{failing.Count} criterio/i euristico/i non soddisfatto/i: {string.Join(", ", failing)}.";
    }

    private static EvidenceSeverity HighestCitedSeverity(IReadOnlyList<Evidence> evidence, IReadOnlyList<EvidenceRef> citations)
    {
        var citedIds = citations.Select(c => c.EvidenceId).ToHashSet();
        var cited = evidence.Where(e => citedIds.Contains(e.EvidenceId)).ToList();
        return cited.Count > 0 ? cited.Max(e => e.Severity) : EvidenceSeverity.Error;
    }
}
