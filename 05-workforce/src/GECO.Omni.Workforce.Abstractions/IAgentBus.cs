namespace GECO.Omni.Workforce;

/// <summary>
/// Il bus degli agenti (doc 07): code persistenti con outbox, consegna at-least-once, scadenze. Chi pubblica ha già
/// impostato mittente, tenant e trust dal contesto di sistema; il bus valida l'envelope e rifiuta ciò che le regole
/// non ammettono (FR-062, NFR-012), registrando tutto nell'audit.
/// </summary>
public interface IAgentBus
{
    /// <summary>Accoda il messaggio. Un id già visto non viene accodato una seconda volta (idempotenza).</summary>
    ValueTask<PublishResult> PublishAsync(BusMessage message, CancellationToken ct = default);

    /// <summary>
    /// Prende in carico fino a <paramref name="max"/> messaggi da consegnare a destinatari di tipo <paramref name="lane"/>,
    /// che non saranno riconsegnati ad altri prima di <paramref name="lease"/>.
    /// </summary>
    ValueTask<IReadOnlyList<BusMessage>> LeaseAsync(AddressKind lane, int max, TimeSpan lease, CancellationToken ct = default);

    /// <summary>Consegna riuscita.</summary>
    ValueTask AckAsync(string messageId, CancellationToken ct = default);

    /// <summary>Consegna fallita: dopo troppi tentativi il messaggio va in dead letter (doc 07 §6).</summary>
    ValueTask<DeliveryFailure> NackAsync(string messageId, string error, CancellationToken ct = default);

    /// <summary>
    /// Rimette in coda un messaggio preso con <see cref="LeaseAsync"/> senza contarlo come tentativo fallito, e non lo riconsegna prima
    /// di <paramref name="notBefore"/> (es. budget esaurito: il task aspetta, non va in dead letter).
    /// </summary>
    ValueTask DeferAsync(string messageId, DateTimeOffset notBefore, CancellationToken ct = default);

    /// <summary>La domanda o richiesta di approvazione di quel thread, anche se chiusa (risposta arrivata o scaduta), o null.</summary>
    ValueTask<BusMessage?> FindRequestAsync(string correlationId, CancellationToken ct = default);

    /// <summary>
    /// Vero se per quel thread c'è una risposta, un esito o un evento arrivato ma non ancora letto dall'agente. Serve al Runner a fine turno:
    /// se il CEO risponde mentre il turno si sta chiudendo, la richiesta è già chiusa ma l'agente <b>sta ancora aspettando</b> quella risposta.
    /// </summary>
    ValueTask<bool> HasUnreadRepliesAsync(AgentIdentity agent, string thread, CancellationToken ct = default);

    /// <summary>Vero se l'agente ha già letto questo messaggio con <c>get_pending</c> (risposte, esiti, eventi): svegliarlo ancora sarebbe un turno a vuoto.</summary>
    ValueTask<bool> WasReadAsync(string messageId, CancellationToken ct = default);

    /// <summary>Un messaggio per id.</summary>
    ValueTask<BusMessage?> GetAsync(string messageId, CancellationToken ct = default);

    /// <summary>
    /// La domanda o richiesta di approvazione aperta nel thread <paramref name="correlationId"/> (la più recente), o null.
    /// Serve al Gateway per instradare reply e pulsanti (FR-004).
    /// </summary>
    ValueTask<BusMessage?> FindOpenRequestAsync(string correlationId, CancellationToken ct = default);

    /// <summary>Domande e richieste di approvazione aperte (per <c>/pendenti</c>).</summary>
    ValueTask<IReadOnlyList<BusMessage>> ListOpenRequestsAsync(string? tenant, CancellationToken ct = default);

    /// <summary>
    /// Le risposte arrivate ai thread di un agente e non ancora lette da lui (<c>get_pending</c>). Con <paramref name="thread"/> solo quelle del
    /// thread di quel task: un'altra sessione dello stesso agente non può prendere la risposta destinata a una sessione diversa.
    /// </summary>
    ValueTask<IReadOnlyList<BusMessage>> TakeRepliesAsync(AgentIdentity agent, string? thread = null, CancellationToken ct = default);

    /// <summary>
    /// Chiude le domande e le richieste di approvazione scadute prima di <paramref name="now"/> e le restituisce: chi chiama
    /// applica <c>onExpire</c>. Una domanda già chiusa non torna due volte.
    /// </summary>
    ValueTask<IReadOnlyList<BusMessage>> CloseExpiredAsync(DateTimeOffset now, CancellationToken ct = default);

    /// <summary>I messaggi di una trace, in ordine (per <c>/trace</c>).</summary>
    ValueTask<IReadOnlyList<BusMessage>> GetTraceAsync(string traceId, CancellationToken ct = default);
}

/// <summary>Esito di <see cref="IAgentBus.PublishAsync"/>.</summary>
/// <param name="Accepted">Vero se il messaggio è in coda (o c'era già).</param>
/// <param name="Reason">Perché è stato rifiutato.</param>
public sealed record PublishResult(bool Accepted, string? Reason = null)
{
    /// <summary>In coda.</summary>
    public static PublishResult Ok { get; } = new(true);

    /// <summary>Rifiutato.</summary>
    public static PublishResult Rejected(string reason) => new(false, reason);
}

/// <summary>Esito di un <see cref="IAgentBus.NackAsync"/>.</summary>
/// <param name="DeadLettered">Vero se il messaggio non sarà più ritentato.</param>
/// <param name="Attempts">Tentativi fatti.</param>
public sealed record DeliveryFailure(bool DeadLettered, int Attempts);
