namespace GECO.Omni.Judge;

/// <summary>Decisione presa da una singola <see cref="IJudgePolicy"/> su un verdetto.</summary>
/// <param name="Action">Azione decisa.</param>
/// <param name="Reason">Motivazione leggibile della decisione.</param>
/// <param name="Parameters">Parametri liberi per l'azione, es. il messaggio di fallback per <see cref="PolicyAction.Gate"/>.</param>
public sealed record PolicyDecision(
    PolicyAction Action,
    string Reason,
    IReadOnlyDictionary<string, string>? Parameters = null);
