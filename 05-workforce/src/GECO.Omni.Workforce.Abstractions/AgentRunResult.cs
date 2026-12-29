namespace GECO.Omni.Workforce;

/// <summary>Esito di un turno di lavoro.</summary>
public sealed record AgentRunResult
{
    /// <summary>Vero se il turno è fallito, scaduto o è stato annullato.</summary>
    public required bool IsError { get; init; }

    /// <summary>Testo finale dell'agente.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Sessione secondo il runtime (per la ripresa).</summary>
    public string? SessionId { get; init; }

    /// <summary>Turni eseguiti dal runtime.</summary>
    public int Turns { get; init; }

    /// <summary>Token consumati (dal runtime, non stimati).</summary>
    public TokenUsage Usage { get; init; } = TokenUsage.Zero;

    /// <summary>Tool call negate durante il turno (policy o permessi statici).</summary>
    public IReadOnlyList<DeniedToolCall> Denials { get; init; } = [];

    /// <summary>Motivo dell'errore, quando <see cref="IsError"/>.</summary>
    public string? ErrorDetail { get; init; }

    /// <summary>Durata secondo il runtime.</summary>
    public TimeSpan Duration { get; init; }

    /// <summary>Vero se il turno si è interrotto perché il <b>nodo</b> è sparito (non per un errore dell'agente): il task va rimesso in coda, non dichiarato fallito.</summary>
    public bool NodeLost { get; init; }
}

/// <summary>Token di un turno, nelle quattro voci che il budget distingue (doc 10 §2).</summary>
/// <param name="InputTokens">Input non in cache.</param>
/// <param name="OutputTokens">Output.</param>
/// <param name="CacheReadTokens">Input letto dalla cache del prompt.</param>
/// <param name="CacheCreationTokens">Input scritto nella cache del prompt.</param>
public sealed record TokenUsage(long InputTokens, long OutputTokens, long CacheReadTokens, long CacheCreationTokens)
{
    /// <summary>Nessun token.</summary>
    public static TokenUsage Zero { get; } = new(0, 0, 0, 0);
}

/// <summary>Una tool call negata.</summary>
/// <param name="ToolUseId">Id della chiamata.</param>
/// <param name="ToolName">Nome del tool.</param>
public sealed record DeniedToolCall(string ToolUseId, string ToolName);

/// <summary>Una finestra di limite del piano (es. <c>five_hour</c>, <c>seven_day</c>).</summary>
/// <param name="Window">Nome della finestra.</param>
/// <param name="Utilization">Quota usata, da 0 a 1.</param>
/// <param name="ResetsAt">Quando la finestra si azzera.</param>
/// <param name="Status">Stato secondo il runtime (es. <c>allowed</c>).</param>
public sealed record PlanUsageWindow(string Window, double Utilization, DateTimeOffset? ResetsAt, string? Status);
