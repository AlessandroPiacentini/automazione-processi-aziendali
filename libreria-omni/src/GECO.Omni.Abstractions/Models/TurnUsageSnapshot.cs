namespace GECO.Omni.Abstractions;

/// <summary>Utilizzo token per una singola chiamata API (turno) all'interno di un run agentico.</summary>
public sealed record TurnUsageSnapshot(
    int TurnNumber,
    int InputTokens,
    int OutputTokens);
