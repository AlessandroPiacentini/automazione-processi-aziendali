using GECO.Omni.Judge;
using GECO.Omni.Judge.Core.Security;

namespace GECO.Omni.Judge.Core.Pipelines.Steps;

/// <summary>
/// Step 4: deduplica le evidenze con stesso <see cref="Evidence.Source"/> e contenuto identico,
/// le ordina cronologicamente e ne redige il contenuto testuale con <see cref="EvidenceScrubber"/>.
/// </summary>
internal sealed class EvidenceNormalizationStep(EvidenceScrubber scrubber) : IJudgmentPipelineStep
{
    public Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct)
    {
        var normalized = context.Evidence
            .GroupBy(e => (e.Source, e.Content))
            .Select(group => group.First())
            .OrderBy(e => e.CollectedAt)
            .Select(e => e with { Content = scrubber.Scrub(e.Content) })
            .ToList();

        context.Evidence.Clear();
        context.Evidence.AddRange(normalized);

        return Task.CompletedTask;
    }
}
