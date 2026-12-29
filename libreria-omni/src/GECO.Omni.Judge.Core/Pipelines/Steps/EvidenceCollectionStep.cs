using System.Collections.Concurrent;
using GECO.Omni.Judge;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Judge.Core.Pipelines.Steps;

/// <summary>
/// Step 3: fan-out sui collector registrati. Le <see cref="JudgmentRequest.InlineEvidence"/> del
/// chiamante passano dirette; per l'<see cref="EvidenceRequest"/> effettiva (override del
/// chiamante o <see cref="Rubric.DefaultEvidence"/>), tutti i collector con <c>CanCollect == true</c>
/// vengono invocati in parallelo (bounded da <see cref="JudgeCoreOptions.MaxDegreeOfParallelism"/>).
/// Un collector che lancia viene loggato e ignorato: non interrompe la raccolta delle evidenze altrui.
/// </summary>
internal sealed class EvidenceCollectionStep(
    IEnumerable<IEvidenceCollector> collectors,
    IOptions<JudgeCoreOptions> options,
    ILogger<EvidenceCollectionStep> logger) : IJudgmentPipelineStep
{
    public async Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct)
    {
        var request = context.Request;

        if (request.InlineEvidence is { Count: > 0 } inline)
            context.Evidence.AddRange(inline);

        var evidenceRequest = request.EvidenceOverride ?? context.Rubric?.DefaultEvidence;
        if (evidenceRequest is null)
            return;

        var applicableCollectors = collectors
            .Where(collector => collector.CanCollect(request.Subject, evidenceRequest))
            .ToList();

        if (applicableCollectors.Count == 0)
            return;

        var collected = new ConcurrentBag<Evidence>();
        var maxDegree = Math.Max(1, options.Value.MaxDegreeOfParallelism);

        await Parallel.ForEachAsync(
            applicableCollectors,
            new ParallelOptions { MaxDegreeOfParallelism = maxDegree, CancellationToken = ct },
            async (collector, token) =>
            {
                try
                {
                    await foreach (var evidence in collector.CollectAsync(request.Subject, evidenceRequest, token))
                        collected.Add(evidence);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex,
                        "Il collector di evidenze '{CollectorId}' ha fallito la raccolta; ignorato.",
                        collector.CollectorId);
                }
            });

        context.Evidence.AddRange(collected);
    }
}
