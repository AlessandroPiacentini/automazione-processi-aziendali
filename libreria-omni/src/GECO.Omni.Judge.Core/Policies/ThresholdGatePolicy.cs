using GECO.Omni.Judge;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Judge.Core.Policies;

/// <summary>
/// Gate se il verdetto complessivo è Fail (che include il caso di un criterio gating fallito —
/// il gating è già applicato in fase di aggregazione del verdetto, prima che questa policy veda
/// il risultato) oppure se <see cref="Verdict.OverallScore"/> scende sotto
/// <see cref="ThresholdGatePolicyOptions.MinimumScore"/>.
/// </summary>
public sealed class ThresholdGatePolicy(IOptions<JudgeCoreOptions> options) : IJudgePolicy
{
    /// <inheritdoc/>
    public int Order => 100;

    /// <inheritdoc/>
    public Task<PolicyDecision?> EvaluateAsync(Verdict verdict, CancellationToken ct = default)
    {
        if (verdict.Outcome == VerdictOutcome.Fail)
        {
            return Task.FromResult<PolicyDecision?>(new PolicyDecision(
                PolicyAction.Gate, "Il verdetto complessivo è Fail (eventuale criterio gating non superato)."));
        }

        var minimumScore = options.Value.Policies.ThresholdGate.MinimumScore;
        if (verdict.OverallScore < minimumScore)
        {
            return Task.FromResult<PolicyDecision?>(new PolicyDecision(
                PolicyAction.Gate,
                $"OverallScore {verdict.OverallScore:F2} sotto la soglia minima {minimumScore:F2}."));
        }

        return Task.FromResult<PolicyDecision?>(null);
    }
}
