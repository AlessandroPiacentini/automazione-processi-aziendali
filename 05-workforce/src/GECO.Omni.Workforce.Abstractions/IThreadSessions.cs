namespace GECO.Omni.Workforce;

/// <summary>
/// Il filo di un task e la sessione del runtime che lo porta avanti (doc 03 §4: <c>--resume</c> nello stesso thread). Una
/// domanda al CEO o un'approvazione fanno finire il turno: quando arriva la risposta, il Runner riprende <b>la stessa sessione</b>,
/// così l'agente ritrova il contesto senza ripeterlo (e senza pagarlo di nuovo).
/// </summary>
public interface IThreadSessions
{
    /// <summary>La sessione del thread, creandola (con un id nuovo, non ancora avviata) se non c'è; <paramref name="taskMessageId"/> è il task che ha aperto il thread.</summary>
    ValueTask<ThreadSession> GetOrCreateAsync(AgentIdentity agent, string threadId, string? taskMessageId = null, CancellationToken ct = default);

    /// <summary>Segna che il runtime ha davvero creato la sessione: da qui in poi si riprende, non si ricrea.</summary>
    ValueTask MarkStartedAsync(AgentIdentity agent, string threadId, CancellationToken ct = default);

    /// <summary>Dimentica il thread (a fine task, o se la sessione non si riprende più).</summary>
    ValueTask ForgetAsync(AgentIdentity agent, string threadId, CancellationToken ct = default);
}

/// <summary>Una sessione di thread.</summary>
/// <param name="SessionId">Id assegnato dal Runner.</param>
/// <param name="Started">Vero se il runtime l'ha già creata (si riprende con <c>--resume</c>).</param>
/// <param name="TaskMessageId">Il task che ha aperto il thread: serve a ritrovare chi lo ha chiesto quando arriva una risposta.</param>
public sealed record ThreadSession(Guid SessionId, bool Started, string? TaskMessageId = null);
