using GECO.Omni.Judge;
using GECO.Omni.Judge.Core.Judges;
using GECO.Omni.Judge.Core.Judges.Heuristics;

namespace GECO.Omni.Judge.Core.Pipelines.Steps;

/// <summary>
/// Step 6: partiziona i criteri foglia della rubrica in euristici (<c>Guidance</c> a convenzione
/// <c>heuristic:</c>) e LLM, invoca solo i judge effettivamente necessari, e fonde i finding in un
/// unico <see cref="Verdict"/>. Rubrica 100% di un solo tipo ⇒ un solo judge invocato (nessuna
/// chiamata LLM per rubriche 100% euristiche); rubrica mista ⇒ <see cref="JudgeIdentity.Kind"/>
/// del verdetto finale è <c>"hybrid"</c>. Nessuna implementazione di <see cref="IJudge"/> lancia
/// mai al chiamante: un fallimento diventa un verdetto <see cref="VerdictOutcome.Inconclusive"/>.
/// </summary>
internal sealed class JudgeStep(IJudge llmJudge, IHeuristicJudge heuristicJudge, TimeProvider? time = null) : IJudgmentPipelineStep
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct)
    {
        var rubric = context.Rubric!;
        var heuristicCriteria = FilterCriteria(rubric.Criteria, c => HeuristicGuidanceParser.IsHeuristic(c.Guidance));
        var llmCriteria = FilterCriteria(rubric.Criteria, c => !HeuristicGuidanceParser.IsHeuristic(c.Guidance));

        if (heuristicCriteria is null)
        {
            // Rubrica 100% LLM: comportamento invariato rispetto a prima di questa story.
            context.Verdict = await llmJudge.JudgeAsync(BuildContext(context, rubric), ct);
            return;
        }

        if (llmCriteria is null)
        {
            // Rubrica 100% euristica: zero chiamate LLM.
            context.Verdict = await heuristicJudge.JudgeAsync(BuildContext(context, rubric), ct);
            return;
        }

        // Rubrica mista: valuta i due sottoinsiemi separatamente, poi fondi i finding.
        var heuristicVerdict = await heuristicJudge.JudgeAsync(
            BuildContext(context, rubric with { Criteria = heuristicCriteria }), ct);
        var llmVerdict = await llmJudge.JudgeAsync(
            BuildContext(context, rubric with { Criteria = llmCriteria }), ct);

        var findings = new List<CriterionFinding>(heuristicVerdict.Findings.Count + llmVerdict.Findings.Count);
        findings.AddRange(heuristicVerdict.Findings);
        findings.AddRange(llmVerdict.Findings);

        var (outcome, overallScore, overallConfidence) = VerdictAggregator.Aggregate(rubric, findings);

        context.Verdict = new Verdict(
            VerdictId: Guid.NewGuid().ToString("N"),
            TenantId: context.Request.TenantId,
            Subject: context.Request.Subject,
            RubricId: rubric.RubricId,
            RubricVersion: rubric.Version,
            Outcome: outcome,
            OverallScore: overallScore,
            Confidence: overallConfidence,
            Findings: findings,
            Summary: $"Verdetto ibrido (euristico + LLM). Euristico: {heuristicVerdict.Summary} — LLM: {llmVerdict.Summary}",
            Judge: new JudgeIdentity($"hybrid:{heuristicVerdict.Judge.JudgeId}+{llmVerdict.Judge.JudgeId}", "hybrid"),
            IssuedAt: _time.GetUtcNow());
    }

    private static JudgmentContext BuildContext(JudgmentPipelineContext context, Rubric rubric) => new(
        context.Request.TenantId, context.Request.Subject, rubric, context.Evidence,
        context.Request.Metadata, context.Request.CaseId);

    /// <summary>
    /// Filtra ricorsivamente l'albero dei criteri mantenendo solo le foglie che soddisfano il
    /// predicato; un nodo con figli sopravvive solo se almeno un figlio sopravvive al filtro.
    /// Restituisce null se nessun criterio sopravvive.
    /// </summary>
    private static IReadOnlyList<RubricCriterion>? FilterCriteria(
        IReadOnlyList<RubricCriterion> criteria, Func<RubricCriterion, bool> predicate)
    {
        List<RubricCriterion>? result = null;

        foreach (var criterion in criteria)
        {
            if (criterion.Children is { Count: > 0 } children)
            {
                var filteredChildren = FilterCriteria(children, predicate);
                if (filteredChildren is not null)
                    (result ??= []).Add(criterion with { Children = filteredChildren });
            }
            else if (predicate(criterion))
            {
                (result ??= []).Add(criterion);
            }
        }

        return result;
    }
}
