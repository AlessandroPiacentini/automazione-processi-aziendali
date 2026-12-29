namespace GECO.Omni.Workforce;

/// <summary>
/// Il canale verso il CEO (oggi Telegram — FR-001, FR-010): il nucleo non sa nulla del canale concreto. In uscita
/// <see cref="SendAsync"/>, in ingresso gli <see cref="InboundEvent"/> che l'adattatore consegna all'<see cref="IInboundHandler"/>.
/// Il canale deve consegnare <b>solo</b> gli eventi dell'utente autorizzato (NFR-005); gli altri li scarta lui e li segnala.
/// </summary>
public interface IUserChannel
{
    /// <summary>Invia un messaggio al CEO; restituisce l'id del messaggio sul canale (serve a collegare reply e pulsanti).</summary>
    ValueTask<string> SendAsync(OutboundMessage message, CancellationToken ct = default);

    /// <summary>Toglie i pulsanti da un messaggio già inviato (decisione presa, richiesta scaduta) e ne aggiorna il testo.</summary>
    ValueTask CloseAsync(string channelMessageId, string newText, CancellationToken ct = default);

    /// <summary>Risponde a un pulsante premuto (la conferma a comparsa sul client).</summary>
    ValueTask AcknowledgeAsync(string callbackId, string text, CancellationToken ct = default);
}

/// <summary>Chi riceve gli eventi del CEO dal canale.</summary>
public interface IInboundHandler
{
    /// <summary>Tratta un evento. Non lancia per un input non valido: lo ignora o risponde.</summary>
    ValueTask HandleAsync(InboundEvent inbound, CancellationToken ct = default);
}

/// <summary>Un messaggio al CEO.</summary>
/// <param name="Text">Testo (il canale lo adatta al proprio formato).</param>
/// <param name="Buttons">Pulsanti in righe; vuoto = nessuno.</param>
/// <param name="Silent">Vero per consegnarlo senza suono.</param>
/// <param name="ReplyToChannelMessageId">Messaggio a cui risponde, se è una risposta.</param>
/// <param name="ForceReply">Vero per chiedere al client di rispondere a questo messaggio (es. la correzione di «Modifica»).</param>
public sealed record OutboundMessage(
    string Text,
    IReadOnlyList<IReadOnlyList<ChannelButton>> Buttons,
    bool Silent = false,
    string? ReplyToChannelMessageId = null,
    bool ForceReply = false)
{
    /// <summary>Un messaggio di solo testo.</summary>
    public static OutboundMessage Plain(string text, bool silent = false) => new(text, [], silent);
}

/// <summary>Un pulsante: etichetta e dato restituito al clic (breve: i canali lo limitano).</summary>
/// <param name="Label">Etichetta.</param>
/// <param name="Data">Dato.</param>
public sealed record ChannelButton(string Label, string Data);

/// <summary>Un evento in ingresso dal canale del CEO.</summary>
public abstract record InboundEvent;

/// <summary>Testo scritto dal CEO (anche un vocale già trascritto, FR-002).</summary>
/// <param name="ChannelUserId">Chi scrive: il canale ha già verificato che sia il CEO.</param>
/// <param name="ChannelMessageId">Id del messaggio sul canale.</param>
/// <param name="Text">Testo.</param>
/// <param name="ReplyToChannelMessageId">Messaggio a cui risponde, se è un reply (FR-004).</param>
/// <param name="FromVoice">Vero se il testo viene da un vocale trascritto.</param>
public sealed record InboundText(string ChannelUserId, string ChannelMessageId, string Text, string? ReplyToChannelMessageId = null, bool FromVoice = false) : InboundEvent;

/// <summary>Un pulsante premuto.</summary>
/// <param name="ChannelUserId">Chi lo ha premuto.</param>
/// <param name="CallbackId">Id da usare per confermare il clic.</param>
/// <param name="ChannelMessageId">Il messaggio che portava il pulsante.</param>
/// <param name="Data">Il dato del pulsante.</param>
public sealed record InboundCallback(string ChannelUserId, string CallbackId, string ChannelMessageId, string Data) : InboundEvent;

/// <summary>
/// La memoria che collega un messaggio del canale a un thread del bus: un reply a quel messaggio torna all'agente giusto
/// <b>senza passare dal classificatore</b> (FR-004). Sopravvive ai riavvii.
/// </summary>
public interface IChannelMessageMap
{
    /// <summary>Ricorda che il messaggio del canale riguarda quel thread.</summary>
    ValueTask RememberAsync(string channelMessageId, ChannelLink link, CancellationToken ct = default);

    /// <summary>Il thread di un messaggio del canale, o null.</summary>
    ValueTask<ChannelLink?> FindAsync(string channelMessageId, CancellationToken ct = default);

    /// <summary>I messaggi del canale che riguardano quel thread (per chiuderli alla scadenza).</summary>
    ValueTask<IReadOnlyList<string>> FindByCorrelationAsync(string correlationId, CancellationToken ct = default);

    /// <summary>Dimentica il collegamento (decisione presa).</summary>
    ValueTask ForgetAsync(string channelMessageId, CancellationToken ct = default);
}

/// <summary>A cosa si riferisce un messaggio del canale.</summary>
/// <param name="Kind">Che cosa è.</param>
/// <param name="CorrelationId">Il thread del bus (domanda o approvazione); per <see cref="ChannelLinkKind.PendingRoute"/> è l'id della richiesta di instradamento.</param>
/// <param name="Tenant">Tenant.</param>
/// <param name="Text">Per <see cref="ChannelLinkKind.PendingRoute"/> il testo originale del CEO da instradare dopo la scelta.</param>
public sealed record ChannelLink(ChannelLinkKind Kind, string CorrelationId, string Tenant, string? Text = null);

/// <summary>Che cosa rappresenta un messaggio del canale.</summary>
public enum ChannelLinkKind
{
    /// <summary>Una domanda di un agente (<c>ask</c>).</summary>
    Ask,
    /// <summary>Una richiesta di approvazione.</summary>
    Approval,
    /// <summary>L'invito a scrivere la correzione per un «Modifica».</summary>
    ApprovalCorrection,
    /// <summary>Una richiesta del Router di scegliere il destinatario di un messaggio ambiguo.</summary>
    PendingRoute,
}

/// <summary>
/// L'interruttore di emergenza (doc 08 §8: <c>/pausa tutti</c>): quando è chiuso nessuna nuova tool call passa dal PolicyEngine e il
/// Runner non avvia turni. Sopravvive ai riavvii: una pausa non si perde se il processo cade.
/// </summary>
public interface IPauseSwitch
{
    /// <summary>Vero se l'agente (o tutto) è in pausa.</summary>
    bool IsPaused(string tenant, string agentId);

    /// <summary>Vero se è in pausa l'intera organizzazione.</summary>
    bool IsAllPaused { get; }

    /// <summary>Mette in pausa tutto.</summary>
    void PauseAll(string by);

    /// <summary>Mette in pausa un agente.</summary>
    void Pause(string tenant, string agentId, string by);

    /// <summary>Toglie tutte le pause.</summary>
    void ResumeAll(string by);

    /// <summary>Toglie la pausa di un agente.</summary>
    void Resume(string tenant, string agentId, string by);

    /// <summary>Gli agenti in pausa (<c>tenant/id</c>).</summary>
    IReadOnlyList<string> PausedAgents { get; }
}
