namespace GECO.Omni.Abstractions;

/// <summary>
/// Risultato finale di un run agentico completo: il testo sintetizzato dal modello più
/// il log di ogni chiamata tool eseguita (o bloccata) durante il run.
/// </summary>
public sealed record AgentRunResult(
    string FinalText,
    IReadOnlyList<ToolCallLogEntry> ToolCallLog,
    int TurnCount,
    AiUsage? TotalUsage,
    AgentRunStatus Status,
    IReadOnlyList<TurnUsageSnapshot> TurnUsages,
    string? ModelName,
    string? ResponseId = null);

public enum AgentRunStatus
{
    Completed,
    MaxTurnsReached,
    Cancelled,
    Error,
}
