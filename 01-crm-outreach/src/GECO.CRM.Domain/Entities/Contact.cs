using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Aggregate root del CRM. Le transizioni di stato che devono lasciare traccia (bounce, risposta,
/// invio, LinkedIn, DM, call) passano dai metodi dedicati, che aggiornano lo stato e registrano
/// l'Activity corrispondente nella stessa operazione — mai uno senza l'altro.
/// </summary>
public class Contact
{
    private readonly List<Activity> _activities = [];

    public Guid Id { get; private set; }
    public Guid? AziendaId { get; private set; }
    /// <summary>
    /// Partizione primaria. Nullable finché il backfill (--backfill-aziende) non ha assegnato
    /// tutti i contatti esistenti — una colonna non-nullable li avrebbe portati a Guid.Empty, una FK
    /// che punta al nulla e sembra valorizzata. <see cref="Segment"/> resta il sotto-segmento dentro
    /// il verticale, invariato.
    /// </summary>
    public Guid? VerticalId { get; private set; }
    /// <summary>Ordinamento della coda di lavoro — non ancora calcolato da nessun processo, il campo esiste per gli stadi futuri della pipeline.</summary>
    public int? PriorityScore { get; private set; }
    /// <summary>Ultimo tocco in uscita (email/DM), per la finestra "un messaggio per persona ogni N giorni" (G10, che però oggi legge le Activity) — distinto da UpdatedAt, che si aggiorna su qualunque modifica.</summary>
    public DateTime? LastTouchedAt { get; private set; }
    public string? Company { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Role { get; set; }
    public string? Email { get; private set; }
    public EmailStatus EmailStatus { get; private set; } = EmailStatus.DaReperire;
    public EmailSource? EmailSource { get; private set; }
    public string? Phone { get; set; }
    public ContactSource Source { get; set; }
    public string Segment { get; set; } = string.Empty;
    public Stage Stage { get; private set; } = Stage.Nuovo;
    public string? LinkedInUrl { get; set; }
    public LinkedInStatus LinkedInStatus { get; private set; } = LinkedInStatus.NonInviato;
    public bool DmSent { get; private set; }
    public DateTime? DmSentAt { get; private set; }
    public string? DmText { get; private set; }
    public string Owner { get; set; } = "Alessandro";
    public string? TemplateKey { get; set; }
    /// <summary>Variante campagna legacy (vertici/operations/it) importata come stringa grezza — l'FK a EmailTemplate arriva in un task successivo.</summary>
    public string? TemplateVariant { get; set; }
    public bool Consent { get; set; }
    public bool Unsubscribed { get; private set; }
    /// <summary>Necessario per contare le disiscrizioni in una finestra temporale (rilevamento anomalie); non previsto dallo schema originale, che aveva solo il flag booleano.</summary>
    public DateTime? UnsubscribedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public IReadOnlyCollection<Activity> Activities => _activities.AsReadOnly();

    private Contact()
    {
    }

    public static Contact Create(string? company, string fullName, string? role, string? segment, ContactSource source, string owner = "Alessandro")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);

        var now = DateTime.UtcNow;
        return new Contact
        {
            Id = Guid.NewGuid(),
            Company = company,
            FullName = fullName,
            Role = role,
            Segment = segment ?? string.Empty,
            Source = source,
            Owner = owner,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    /// <summary>
    /// Hydration di uno stato già noto (import/seed), senza passare dai metodi di transizione:
    /// quelli registrano anche un'Activity, e nel seeding le activity arrivano già esplicite dalla
    /// fonte legacy — chiamarli qui duplicherebbe la timeline.
    /// </summary>
    public void ApplyImportedState(string? email, EmailStatus emailStatus, EmailSource? emailSource, Stage stage, LinkedInStatus linkedInStatus, bool dmSent, DateTime? dmSentAt)
    {
        Email = email;
        EmailStatus = emailStatus;
        EmailSource = emailSource;
        Stage = stage;
        LinkedInStatus = linkedInStatus;
        DmSent = dmSent;
        DmSentAt = dmSentAt;
        Touch();
    }

    public void UpdateEmail(string email, EmailSource source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        Email = email;
        EmailSource = source;
        if (EmailStatus == EmailStatus.DaReperire)
        {
            EmailStatus = EmailStatus.Probabile;
        }
        Touch();
    }

    public void MarkEmailSent(string templateKey, Guid? decisionId = null, Guid? messageTemplateVersionId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateKey);
        TemplateKey = templateKey;
        if (Stage == Stage.Nuovo)
        {
            Stage = Stage.Contattato;
        }
        AddActivity(
            ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker, $"Template: {templateKey}",
            templateKey: templateKey, decisionId: decisionId, messageTemplateVersionId: messageTemplateVersionId);
        Touch();
    }

    /// <summary>Soft (4xx) è temporaneo — non va marcato NonValida/Bounced, solo tracciato per eventuale retry.</summary>
    public void MarkBounced(string? reason = null, BounceType bounceType = BounceType.Hard, Guid? decisionId = null)
    {
        if (bounceType == BounceType.Hard)
        {
            EmailStatus = EmailStatus.Bounced;
        }
        AddActivity(ActivityType.EmailBounce, ActivityChannel.Email, ActivityActor.Worker, reason, bounceType: bounceType, decisionId: decisionId);
        Touch();
    }

    public void RecordReply(string text, ActivityOutcome? outcome = null, ActivityActor actor = ActivityActor.Worker, Guid? decisionId = null)
    {
        Stage = Stage.Risposto;
        AddActivity(ActivityType.EmailRisposta, ActivityChannel.Email, actor, text, outcome: outcome, decisionId: decisionId);
        Touch();
    }

    public void RegisterLinkedInRequestSent(Guid? decisionId = null)
    {
        LinkedInStatus = LinkedInStatus.InSospeso;
        AddActivity(ActivityType.RichiestaLinkedIn, ActivityChannel.LinkedIn, ActivityActor.Utente, decisionId: decisionId);
        Touch();
    }

    public void RegisterLinkedInAccepted(Guid? decisionId = null)
    {
        LinkedInStatus = LinkedInStatus.Accettato;
        AddActivity(ActivityType.LinkedInAccettato, ActivityChannel.LinkedIn, ActivityActor.Utente, decisionId: decisionId);
        Touch();
    }

    public void RegisterDmSent(string text, Guid? decisionId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        DmSent = true;
        DmSentAt = DateTime.UtcNow;
        DmText = text;
        AddActivity(ActivityType.DmInviato, ActivityChannel.LinkedIn, ActivityActor.Utente, text, decisionId: decisionId);
        Touch();
    }

    public void RegisterDmReply(string text, ActivityOutcome? outcome = null, Guid? decisionId = null)
    {
        Stage = Stage.Risposto;
        AddActivity(ActivityType.DmRisposta, ActivityChannel.LinkedIn, ActivityActor.Utente, text, outcome: outcome, decisionId: decisionId);
        Touch();
    }

    public void ScheduleCall(DateTime? scheduledAt = null, string? note = null, Guid? decisionId = null)
    {
        Stage = Stage.CallFissata;
        AddActivity(ActivityType.CallFissata, ActivityChannel.Manuale, ActivityActor.Utente, note, scheduledAt: scheduledAt, decisionId: decisionId);
        Touch();
    }

    /// <summary>
    /// Chiude/aggiorna il ciclo di una call con un esito granulare, in un'azione sola (Stage + Activity
    /// insieme, come <see cref="RecordReply"/>). Vinta/Persa chiudono la pipeline (Stage→Vinto/Perso);
    /// InCorso/Rimandata/NoShow lasciano la call aperta (Stage resta CallFissata) — estende il modello
    /// binario Vinto/Perso senza rompere <see cref="RecordCallOutcome"/>, già in uso.
    /// </summary>
    public void RecordCallEsito(CallEsito esito, string? note = null, ActivityActor actor = ActivityActor.Utente, Guid? decisionId = null)
    {
        Stage = esito switch
        {
            CallEsito.Vinta => Stage.Vinto,
            CallEsito.Persa => Stage.Perso,
            _ => Stage.CallFissata
        };
        AddActivity(ActivityType.EsitoCall, ActivityChannel.Manuale, actor, note, callEsito: esito, decisionId: decisionId);
        Touch();
    }

    /// <summary>Compatibilità con l'UI/MCP esistenti (solo Vinto/Perso, nota obbligatoria) — delega a <see cref="RecordCallEsito"/>.</summary>
    public void RecordCallOutcome(Stage outcome, string note, ActivityActor actor = ActivityActor.Utente)
    {
        if (outcome != Stage.Vinto && outcome != Stage.Perso)
        {
            throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "L'esito di una call può essere solo Vinto o Perso.");
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(note);

        RecordCallEsito(outcome == Stage.Vinto ? CallEsito.Vinta : CallEsito.Persa, note, actor);
    }

    public void AddNote(string text, ActivityActor actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        AddActivity(ActivityType.Nota, ActivityChannel.Manuale, actor, text);
        Touch();
    }

    public void SetStage(Stage stage)
    {
        Stage = stage;
        Touch();
    }

    /// <summary>Correzione manuale (es. verifica umana di un indirizzo dedotto), non un evento con Activity propria — mirror di SetStage.</summary>
    public void SetEmailStatus(EmailStatus emailStatus)
    {
        EmailStatus = emailStatus;
        Touch();
    }

    /// <summary>Correzione manuale (es. Bloccato/NonCollegabile, per cui non esiste un evento dedicato come RegisterLinkedInRequestSent/Accepted), non un evento con Activity propria — mirror di SetStage/SetEmailStatus.</summary>
    public void SetLinkedInStatus(LinkedInStatus linkedInStatus)
    {
        LinkedInStatus = linkedInStatus;
        Touch();
    }

    public void Unsubscribe()
    {
        if (!Unsubscribed)
        {
            UnsubscribedAt = DateTime.UtcNow;
        }
        Unsubscribed = true;
        Touch();
    }

    /// <summary>Collega il contatto a un'Azienda: Company diventa derivato dal nome dell'azienda — resta un campo scrivibile per compatibilità con UI/MCP/export già live, ma da qui in poi questo è il modo corretto di tenerlo allineato.</summary>
    public void AssignToAzienda(Guid aziendaId, string aziendaName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(aziendaName);
        AziendaId = aziendaId;
        Company = aziendaName;
        Touch();
    }

    public void AssignToVertical(Guid verticalId)
    {
        VerticalId = verticalId;
        Touch();
    }

    public void SetPriorityScore(int priorityScore)
    {
        PriorityScore = priorityScore;
        Touch();
    }

    /// <summary>Registra un tocco in uscita (email/DM) — non chiamato da nessun metodo: G10 oggi legge le Activity EmailInviata, non questo campo.</summary>
    public void TouchNow()
    {
        LastTouchedAt = DateTime.UtcNow;
        Touch();
    }

    private void AddActivity(
        ActivityType type, ActivityChannel channel, ActivityActor actor, string? text = null,
        ActivityOutcome? outcome = null, string? templateKey = null, DateTime? scheduledAt = null, CallEsito? callEsito = null,
        BounceType? bounceType = null, Guid? decisionId = null, Guid? messageTemplateVersionId = null)
    {
        _activities.Add(Activity.Create(
            Id, type, channel, actor, text, outcome: outcome, templateKey: templateKey, scheduledAt: scheduledAt,
            callEsito: callEsito, bounceType: bounceType, decisionId: decisionId, messageTemplateVersionId: messageTemplateVersionId));
    }

    private void Touch() => UpdatedAt = DateTime.UtcNow;
}
