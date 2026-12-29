namespace GECO.Omni.Abstractions;

/// <summary>
/// Snapshot serializzabile dello stato interno dell'orchestratore al momento della sospensione.
/// Contiene tutto il necessario per reidratare il run in <c>ResumeStreamingAsync</c>.
/// </summary>
[method: System.Text.Json.Serialization.JsonConstructor]
public sealed record AgentStateSnapshot(
    int TurnNumber,
    int MaxTurns,
    IReadOnlyList<AiToolCall> PendingToolCalls,
    IReadOnlyList<AiMessage> Messages,
    IReadOnlyList<ToolCallLogEntry> ToolCallLog,
    IReadOnlyList<TurnUsageSnapshot> TurnUsages,
    AiUsage? AccumulatedUsage,
    string? ModelOverride,
    string? LastResponseId,
    /// <summary>
    /// Risultati delle chiamate di <see cref="PendingToolCalls"/> già concluse prima della sospensione con un
    /// risultato definitivo: eseguite fino in fondo (F0.7) oppure <b>negate</b> (negate dalla strategia di
    /// approvazione, tool sconosciuto, capability token non valido: F0.9). Alla ripresa vengono riusate: il tool
    /// non viene rieseguito (una chiamata negata non si esegue mai), i suoi eventi non vengono riemessi (il
    /// consumatore li ha già visti) e il log non si duplica. Restano fuori, e alla ripresa si eseguono, solo le
    /// chiamate sospese <i>prima</i> dell'esecuzione (l'approvazione umana le fa eseguire, una volta) e quelle il
    /// cui risultato chiede la riesecuzione (<see cref="ToolDispatchResult.ReexecuteOnResume"/>).
    /// <c>null</c> per gli snapshot salvati prima di F0.7: comportamento di allora (tutte rieseguite).
    /// </summary>
    IReadOnlyList<ToolDispatchResult>? CompletedToolCalls = null)
{
    /// <summary>
    /// Costruttore a 9 parametri, quello che il record aveva PRIMA di <see cref="CompletedToolCalls"/> (F0.7): tiene
    /// la firma IL per i pacchetti già compilati (vedi <see cref="ToolDispatchResult"/>). Non rimuovere.
    /// </summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public AgentStateSnapshot(
        int TurnNumber,
        int MaxTurns,
        IReadOnlyList<AiToolCall> PendingToolCalls,
        IReadOnlyList<AiMessage> Messages,
        IReadOnlyList<ToolCallLogEntry> ToolCallLog,
        IReadOnlyList<TurnUsageSnapshot> TurnUsages,
        AiUsage? AccumulatedUsage,
        string? ModelOverride,
        string? LastResponseId)
        : this(TurnNumber, MaxTurns, PendingToolCalls, Messages, ToolCallLog, TurnUsages, AccumulatedUsage,
            ModelOverride, LastResponseId, null)
    {
    }
}
