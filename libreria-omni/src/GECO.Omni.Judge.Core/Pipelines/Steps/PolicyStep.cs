using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Pipelines.Steps;

/// <summary>
/// Step 8: valuta le <see cref="IJudgePolicy"/> registrate per <see cref="IJudgePolicy.Order"/>
/// crescente e accoda in <see cref="JudgmentPipelineContext.Decisions"/> ogni decisione non nulla.
/// Non si ferma alla prima decisione (es. un <see cref="PolicyAction.Gate"/>): tutte le policy
/// applicabili vengono valutate, così un gate e un alert possono coesistere sullo stesso verdetto.
/// <see cref="PolicyOutcome.WasGated"/>/<see cref="PolicyOutcome.EscalatedToHuman"/> vengono
/// derivati da queste decisioni al termine della pipeline, in <c>JudgeService</c>.
/// </summary>
internal sealed class PolicyStep(IEnumerable<IJudgePolicy> policies) : IJudgmentPipelineStep
{
    private readonly IReadOnlyList<IJudgePolicy> _orderedPolicies = [.. policies.OrderBy(p => p.Order)];

    public async Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct)
    {
        if (context.Verdict is null)
            return;

        foreach (var policy in _orderedPolicies)
        {
            var decision = await policy.EvaluateAsync(context.Verdict, ct);
            if (decision is not null)
                context.Decisions.Add(decision);
        }
    }
}
