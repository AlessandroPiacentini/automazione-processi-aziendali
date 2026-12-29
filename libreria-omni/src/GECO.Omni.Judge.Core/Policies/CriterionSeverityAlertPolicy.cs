using GECO.Omni.Judge;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Judge.Core.Policies;

/// <summary>
/// Genera un alert quando un finding il cui <see cref="CriterionFinding.CriterionId"/> ha uno dei
/// prefissi configurati (es. <c>"security."</c>) riporta una severità pari o superiore alla soglia
/// configurata per quel prefisso. Nessuna regola configurata ⇒ non genera mai un alert.
/// </summary>
public sealed class CriterionSeverityAlertPolicy(IOptions<JudgeCoreOptions> options) : IJudgePolicy
{
    /// <inheritdoc/>
    public int Order => 200;

    /// <inheritdoc/>
    public Task<PolicyDecision?> EvaluateAsync(Verdict verdict, CancellationToken ct = default)
    {
        var rules = options.Value.Policies.CriterionSeverityAlert.Rules;
        if (rules.Count == 0)
            return Task.FromResult<PolicyDecision?>(null);

        var triggered = verdict.Findings
            .Where(f => rules.Any(r =>
                f.CriterionId.StartsWith(r.CriterionPrefix, StringComparison.Ordinal) && f.Severity >= r.MinSeverity))
            .Select(f => f.CriterionId)
            .ToList();

        if (triggered.Count == 0)
            return Task.FromResult<PolicyDecision?>(null);

        return Task.FromResult<PolicyDecision?>(new PolicyDecision(
            PolicyAction.Alert,
            $"{triggered.Count} finding con severità elevata su criteri sorvegliati: {string.Join(", ", triggered)}.",
            new Dictionary<string, string> { ["criterionIds"] = string.Join(",", triggered) }));
    }
}
