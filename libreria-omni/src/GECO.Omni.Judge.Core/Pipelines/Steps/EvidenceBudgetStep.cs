using GECO.Omni.Judge;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Judge.Core.Pipelines.Steps;

/// <summary>
/// Step 5: taglia le evidenze per rientrare in <see cref="JudgeCoreOptions.MaxEvidenceTokens"/>,
/// dando priorità a <see cref="Evidence.Severity"/> decrescente e poi a recency. Le evidenze
/// tagliate non vengono perse dal <c>CaseFile</c> (restano nella lista originale accumulata da
/// <see cref="EvidenceCollectionStep"/>/<see cref="EvidenceNormalizationStep"/> a monte di questo
/// step) — qui viene solo ridotto l'insieme passato al judge, con il conteggio in
/// <see cref="JudgmentPipelineContext.OmittedEvidenceCount"/>.
/// </summary>
internal sealed class EvidenceBudgetStep(IOptions<JudgeCoreOptions> options) : IJudgmentPipelineStep
{
    public Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct)
    {
        var maxTokens = options.Value.MaxEvidenceTokens;

        var prioritized = context.Evidence
            .Select(e => (Evidence: e, Tokens: e.TokenEstimate > 0 ? e.TokenEstimate : EstimateTokens(e.Content)))
            .OrderByDescending(x => x.Evidence.Severity)
            .ThenByDescending(x => x.Evidence.CollectedAt)
            .ToList();

        var kept = new List<Evidence>();
        var runningTotal = 0;
        var omitted = 0;

        foreach (var (evidence, tokens) in prioritized)
        {
            // Tiene sempre almeno un'evidenza, anche se da sola eccede il budget:
            // un contesto vuoto è peggio di uno leggermente sopra budget.
            if (kept.Count > 0 && runningTotal + tokens > maxTokens)
            {
                omitted++;
                continue;
            }

            kept.Add(evidence);
            runningTotal += tokens;
        }

        context.Evidence.Clear();
        context.Evidence.AddRange(kept.OrderBy(e => e.CollectedAt));
        context.OmittedEvidenceCount = omitted;

        return Task.CompletedTask;
    }

    private static int EstimateTokens(string content) => Math.Max(1, content.Length / 4);
}
