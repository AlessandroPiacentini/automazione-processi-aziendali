using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Policies;

/// <summary>
/// Policy di default: registra sempre il verdetto senza alcuna azione ulteriore. Valutata per
/// ultima (<see cref="Order"/> massimo) — non è mutuamente esclusiva con le altre policy: dato
/// che <c>PolicyStep</c> raccoglie le decisioni di tutte le policy applicabili (non si ferma alla
/// prima), questa policy garantisce che ogni verdetto abbia almeno una decisione registrata.
/// </summary>
public sealed class ReportOnlyPolicy : IJudgePolicy
{
    /// <inheritdoc/>
    public int Order => int.MaxValue;

    /// <inheritdoc/>
    public Task<PolicyDecision?> EvaluateAsync(Verdict verdict, CancellationToken ct = default) =>
        Task.FromResult<PolicyDecision?>(
            new PolicyDecision(PolicyAction.ReportOnly, "Nessuna azione specifica configurata per questo verdetto."));
}
