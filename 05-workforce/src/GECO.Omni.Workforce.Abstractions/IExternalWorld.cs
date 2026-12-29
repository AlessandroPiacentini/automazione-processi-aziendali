namespace GECO.Omni.Workforce;

/// <summary>
/// Il lettore in quarantena (doc 08 §2): un modello <b>senza alcun tool</b>, a sessione usa-e-getta, che trasforma un contenuto esterno grezzo in JSON. Il suo output non è fidato:
/// lo valida il codice (<c>QuarantineService</c>).
/// </summary>
public interface IQuarantineModel
{
    /// <summary>Estrae i campi dal contenuto. Restituisce il testo prodotto dal modello, o null se non è riuscito.</summary>
    /// <param name="instruction">Le istruzioni di estrazione (scritte dal codice, con lo schema).</param>
    /// <param name="content">Il contenuto esterno, già ripulito dai caratteri di controllo e troncato.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask<string?> ExtractAsync(string instruction, string content, CancellationToken ct = default);
}

/// <summary>Un lead nel CRM (solo campi strutturati: il testo libero scritto dal lead non entra qui, passa dalla quarantena).</summary>
/// <param name="Id">Id nel CRM.</param>
/// <param name="Name">Nome.</param>
/// <param name="Phone">Telefono (non arriva mai all'agente: lo usa solo il codice che invia).</param>
/// <param name="Stage">Fase: <c>nuovo</c>, <c>in_setting</c>, <c>call_fissata</c>, <c>perso</c>.</param>
/// <param name="Source">Da dove arriva.</param>
/// <param name="Consent">Il lead ha dato il consenso a essere contattato su WhatsApp.</param>
/// <param name="CreatedAt">Quando è entrato.</param>
public sealed record Lead(string Id, string Name, string? Phone, string Stage, string Source, bool Consent, DateTimeOffset CreatedAt);

/// <summary>Il CRM dei lead: un'astrazione, perché le credenziali sono un'altra cosa.</summary>
public interface ICrmClient
{
    /// <summary>I lead nati dopo l'istante indicato.</summary>
    /// <param name="tenant">Il tenant.</param>
    /// <param name="since">Dopo quando.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask<IReadOnlyList<Lead>> NewLeadsAsync(string tenant, DateTimeOffset since, CancellationToken ct = default);

    /// <summary>Un lead per id, o null.</summary>
    /// <param name="tenant">Il tenant.</param>
    /// <param name="leadId">L'id.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask<Lead?> GetLeadAsync(string tenant, string leadId, CancellationToken ct = default);

    /// <summary>Il lead dato il numero di telefono (per i messaggi in arrivo), o null.</summary>
    /// <param name="tenant">Il tenant.</param>
    /// <param name="phone">Il telefono normalizzato.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask<Lead?> FindByPhoneAsync(string tenant, string phone, CancellationToken ct = default);

    /// <summary>Aggiorna fase e nota del lead.</summary>
    /// <param name="tenant">Il tenant.</param>
    /// <param name="leadId">L'id.</param>
    /// <param name="stage">La nuova fase.</param>
    /// <param name="note">Una nota (testo scritto dal nostro sistema).</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask UpdateLeadAsync(string tenant, string leadId, string stage, string? note, CancellationToken ct = default);
}

/// <summary>Invia messaggi WhatsApp. È l'unico punto da cui esce un messaggio ai lead, e lo chiama solo il codice dopo l'approvazione del CEO.</summary>
public interface IWhatsAppSender
{
    /// <summary>Invia un testo a un numero.</summary>
    /// <param name="phone">Il numero (dal CRM, mai dall'agente).</param>
    /// <param name="text">Il testo approvato.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask SendTextAsync(string phone, string text, CancellationToken ct = default);
}

/// <summary>Pubblica sui social (preferibilmente via API). Lo chiama solo il codice dopo l'approvazione del CEO.</summary>
public interface ISocialPublisher
{
    /// <summary>Risponde a un commento o a un messaggio.</summary>
    /// <param name="platform">La piattaforma.</param>
    /// <param name="targetId">L'id del commento o del messaggio sulla piattaforma (dal registro dei riferimenti raccolti).</param>
    /// <param name="text">Il testo approvato.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask ReplyAsync(string platform, string targetId, string text, CancellationToken ct = default);

    /// <summary>Pubblica un post.</summary>
    /// <param name="platform">La piattaforma.</param>
    /// <param name="text">Il testo approvato.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask PostAsync(string platform, string text, CancellationToken ct = default);
}

/// <summary>Un riferimento a qualcosa che il sistema ha raccolto dal mondo esterno (commento, messaggio, contatto): l'agente lo cita per id, il destinatario vero lo conosce solo il codice.</summary>
/// <param name="Id">Id del riferimento (<c>ref_…</c>).</param>
/// <param name="Tenant">Il tenant.</param>
/// <param name="Kind"><c>whatsapp</c> o <c>social</c>.</param>
/// <param name="Platform">La piattaforma (<c>instagram</c>…) per i social.</param>
/// <param name="Target">Il destinatario vero (numero, id del commento): non arriva mai all'agente.</param>
/// <param name="Agent">L'agente a cui è stato consegnato.</param>
/// <param name="CreatedAt">Quando.</param>
public sealed record CollectedReference(string Id, string Tenant, string Kind, string? Platform, string Target, string Agent, DateTimeOffset CreatedAt);

/// <summary>Il registro dei riferimenti raccolti: è la allowlist dei destinatari (T6). Un agente può rispondere solo a ciò che il sistema ha raccolto per lui.</summary>
public interface IReferenceStore
{
    /// <summary>Registra un riferimento (idempotente sull'id).</summary>
    /// <param name="reference">Il riferimento.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask AddAsync(CollectedReference reference, CancellationToken ct = default);

    /// <summary>Un riferimento del tenant, o null.</summary>
    /// <param name="tenant">Il tenant.</param>
    /// <param name="id">L'id.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask<CollectedReference?> FindAsync(string tenant, string id, CancellationToken ct = default);
}
