namespace GECO.Omni.Judge;

/// <summary>Esito complessivo della valutazione di tutte le <see cref="IJudgePolicy"/> registrate su un verdetto.</summary>
/// <param name="Decisions">Decisioni prese, nell'ordine di valutazione delle policy.</param>
/// <param name="WasGated">True se almeno una policy ha deciso <see cref="PolicyAction.Gate"/>.</param>
/// <param name="EscalatedToHuman">True se almeno una policy ha deciso <see cref="PolicyAction.EscalateHuman"/>.</param>
public sealed record PolicyOutcome(
    IReadOnlyList<PolicyDecision> Decisions,
    bool WasGated,
    bool EscalatedToHuman);
