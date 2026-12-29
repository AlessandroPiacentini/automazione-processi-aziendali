using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

/// <summary>Evento della timeline di un Contact — chi ha fatto cosa, quando, su quale canale.</summary>
public class Activity
{
    public Guid Id { get; private set; }
    public Guid ContactId { get; private set; }
    public ActivityType Type { get; private set; }
    public ActivityChannel Channel { get; private set; }
    public ActivityActor Actor { get; private set; }
    public string? Text { get; private set; }
    public DateTime Timestamp { get; private set; }

    /// <summary>Sentiment strutturato — valorizzato su DmRisposta/EmailRisposta.</summary>
    public ActivityOutcome? Outcome { get; private set; }
    /// <summary>Template usato per l'invio — valorizzato su EmailInviata.</summary>
    public string? TemplateKey { get; private set; }
    /// <summary>Data/ora della call fissata — valorizzato su CallFissata.</summary>
    public DateTime? ScheduledAt { get; private set; }
    /// <summary>Esito granulare della call — valorizzato su EsitoCall.</summary>
    public CallEsito? CallEsito { get; private set; }
    /// <summary>Soft (4xx, temporaneo) vs Hard (5xx, definitivo) — valorizzato su EmailBounce.</summary>
    public BounceType? BounceType { get; private set; }
    /// <summary>
    /// Distingue una risposta umana da un auto-responder (fuori sede, conferma di
    /// lettura): la condizione di stop del motore di sequenza deve ignorare quest'ultima, mai
    /// interrompere un follow-up per un messaggio automatico. Sotto la pipeline attuale di
    /// <c>InboundMailWorker</c> resta sempre <c>false</c> per costruzione — un messaggio riconosciuto
    /// come auto-submitted non arriva mai a creare un'Activity sul Contact, solo un <c>InboundMessage</c>
    /// di audit (garanzia più forte del flag stesso, non un difetto). Il campo esiste per completezza di
    /// schema e per eventuali percorsi futuri (import diretto, correzione manuale) che potrebbero
    /// registrare un'Activity già sapendo che è automatica.
    /// </summary>
    public bool IsAutoReply { get; private set; }

    /// <summary>Il ragionamento che ha prodotto questa activity — il ponte tra azione e audit trail.</summary>
    public Guid? DecisionId { get; private set; }
    /// <summary>Valorizzato solo insieme a DecisionId, via LinkDecision — mai al momento della sola Create (Contact non conosce la versione del playbook usata dalla decisione).</summary>
    public string? PlaybookVersion { get; private set; }
    public string? TemplateVersionId { get; private set; }
    /// <summary>
    /// Il braccio champion/challenger (MessageTemplateVersion.Id) usato per questo
    /// invio, valorizzato su EmailInviata. Campo distinto dal <see cref="TemplateVersionId"/> stringa
    /// sopra (quello è metadato libero collegato a LinkDecision/AgentDecision; questo è una FK
    /// tipizzata verso l'entità di sperimentazione) — nomi diversi di proposito per
    /// non confondere i due concetti.
    /// </summary>
    public Guid? MessageTemplateVersionId { get; private set; }

    private Activity()
    {
    }

    /// <summary>
    /// Collega l'activity al ragionamento che l'ha prodotta — valorizzabile una sola volta (un'activity
    /// appartiene a una decisione sola): se DecisionId è già impostato, sia da qui sia dal parametro
    /// opzionale di Create, un secondo tentativo lancia.
    /// </summary>
    public void LinkDecision(Guid decisionId, string playbookVersion, string? templateVersionId = null)
    {
        if (DecisionId is not null)
        {
            throw new InvalidOperationException("Questa activity è già collegata a una decisione.");
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(playbookVersion);

        DecisionId = decisionId;
        PlaybookVersion = playbookVersion;
        TemplateVersionId = templateVersionId;
    }

    /// <summary>Backfill una-tantum: popola TemplateKey su un'EmailInviata storica il cui testo legacy era "Template: X".</summary>
    public void SetTemplateKey(string templateKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateKey);
        TemplateKey = templateKey;
    }

    /// <summary>Backfill una-tantum o classificazione automatica in ingresso — sempre sovrascrivibile a mano.</summary>
    public void SetOutcome(ActivityOutcome outcome) => Outcome = outcome;

    /// <summary>Riclassificazione manuale (outreach_reclassify_activity) — es. una EmailRisposta arrivata su LinkedIn corretta in DmRisposta.</summary>
    public void SetType(ActivityType type) => Type = type;

    /// <summary>Riclassificazione manuale (outreach_reclassify_activity).</summary>
    public void SetChannel(ActivityChannel channel) => Channel = channel;

    /// <summary>Correzione manuale del timestamp (outreach_reclassify_activity) — es. un evento importato con data sbagliata.</summary>
    public void SetTimestamp(DateTime timestamp) => Timestamp = timestamp;

    public static Activity Create(
        Guid contactId, ActivityType type, ActivityChannel channel, ActivityActor actor, string? text = null,
        ActivityOutcome? outcome = null, string? templateKey = null, DateTime? scheduledAt = null,
        CallEsito? callEsito = null, BounceType? bounceType = null, Guid? decisionId = null, bool isAutoReply = false,
        Guid? messageTemplateVersionId = null) =>
        Create(contactId, type, channel, actor, text, DateTime.UtcNow, outcome, templateKey, scheduledAt, callEsito, bounceType, decisionId, isAutoReply, messageTemplateVersionId);

    /// <summary>Ricostruisce un'activity storica con un timestamp noto (import/seed) invece del momento corrente.</summary>
    public static Activity Create(
        Guid contactId, ActivityType type, ActivityChannel channel, ActivityActor actor, string? text, DateTime timestamp,
        ActivityOutcome? outcome = null, string? templateKey = null, DateTime? scheduledAt = null,
        CallEsito? callEsito = null, BounceType? bounceType = null, Guid? decisionId = null, bool isAutoReply = false,
        Guid? messageTemplateVersionId = null)
    {
        return new Activity
        {
            Id = Guid.NewGuid(),
            ContactId = contactId,
            Type = type,
            Channel = channel,
            Actor = actor,
            Text = text,
            Timestamp = timestamp,
            Outcome = outcome,
            DecisionId = decisionId,
            TemplateKey = templateKey,
            ScheduledAt = scheduledAt,
            CallEsito = callEsito,
            BounceType = bounceType,
            IsAutoReply = isAutoReply,
            MessageTemplateVersionId = messageTemplateVersionId
        };
    }
}
