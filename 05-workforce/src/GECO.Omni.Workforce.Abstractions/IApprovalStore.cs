namespace GECO.Omni.Workforce;

/// <summary>
/// Le approvazioni del CEO (FR-051, FR-052). Un'approvazione vale per <b>una</b> tool call: stesso agente, stessa
/// capability, stesso tool, stessi argomenti (hash canonico). Il PolicyEngine la consuma quando la tool call passa.
/// </summary>
public interface IApprovalStore
{
    /// <summary>Registra una richiesta in attesa.</summary>
    ValueTask CreateAsync(ApprovalRecord request, CancellationToken ct = default);

    /// <summary>Una richiesta per id (il <c>correlationId</c> del thread dell'approvazione).</summary>
    ValueTask<ApprovalRecord?> GetAsync(string approvalId, CancellationToken ct = default);

    /// <summary>
    /// Registra la decisione su una richiesta ancora in attesa. Falso se la richiesta non esiste o non è più in attesa
    /// (già decisa, scaduta): la seconda risposta a un pulsante non cambia nulla.
    /// </summary>
    ValueTask<bool> DecideAsync(string approvalId, ApprovalStatus status, string decidedBy, string? note, DateTimeOffset at, CancellationToken ct = default);

    /// <summary>Segna scaduta una richiesta in attesa, o già approvata ma non ancora usata (la richiesta è scaduta mentre arrivava l'esito). Falso se non lo era più.</summary>
    ValueTask<bool> MarkExpiredAsync(string approvalId, DateTimeOffset at, CancellationToken ct = default);

    /// <summary>
    /// Consuma un'approvazione concessa e non scaduta che corrisponde esattamente alla tool call. Vero una volta sola.
    /// </summary>
    ValueTask<ApprovalRecord?> TryConsumeAsync(AgentIdentity agent, string capability, string toolName, string argumentsHash, DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>Una richiesta di approvazione.</summary>
/// <param name="Id">Id (coincide con il <c>correlationId</c> del thread).</param>
/// <param name="Agent">Chi la chiede.</param>
/// <param name="Capability">Capability richiesta (doc 05 §1.1).</param>
/// <param name="ToolName">Tool che l'agente chiamerà.</param>
/// <param name="ArgumentsHash">Hash canonico degli argomenti approvati.</param>
/// <param name="Preview">Anteprima per il CEO (testo dell'agente: non fidato, mostrato come tale).</param>
/// <param name="TraceId">Trace.</param>
/// <param name="CreatedAt">Creazione.</param>
/// <param name="ExpiresAt">Scadenza della richiesta; un'approvazione concessa vale fino a <see cref="UsableUntil"/>.</param>
/// <param name="Status">Stato.</param>
/// <param name="DecidedBy">Chi ha deciso.</param>
/// <param name="Note">Nota del CEO (per «Modifica» è la correzione).</param>
/// <param name="UsableUntil">Fino a quando un'approvazione concessa si può consumare.</param>
public sealed record ApprovalRecord(
    string Id,
    AgentIdentity Agent,
    string Capability,
    string ToolName,
    string ArgumentsHash,
    string Preview,
    string TraceId,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    ApprovalStatus Status = ApprovalStatus.Pending,
    string? DecidedBy = null,
    string? Note = null,
    DateTimeOffset? UsableUntil = null);

/// <summary>Stato di un'approvazione.</summary>
public enum ApprovalStatus
{
    /// <summary>In attesa del CEO.</summary>
    Pending,
    /// <summary>Approvata, non ancora usata.</summary>
    Approved,
    /// <summary>Il CEO ha chiesto una modifica: non vale come approvazione.</summary>
    Modified,
    /// <summary>Rifiutata.</summary>
    Rejected,
    /// <summary>Scaduta senza risposta.</summary>
    Expired,
    /// <summary>Approvata e usata dalla tool call.</summary>
    Consumed,
}
