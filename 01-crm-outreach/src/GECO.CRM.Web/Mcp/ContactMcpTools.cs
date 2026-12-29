using System.ComponentModel;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Seeding;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

[McpServerToolType]
public static class ContactMcpTools
{
    [McpServerTool(Name = "outreach_search"), Description(
        "Cerca/filtra i contatti del CRM per stage, segmento, stato email, stato LinkedIn, fonte, owner o testo libero (azienda/nome/email). Paginato.")]
    public static async Task<McpContactSearchResultDto> Search(
        IContactRepository repository,
        IVerticalRepository verticalRepository,
        [Description("Stage pipeline: Nuovo, Contattato, Accettato, Risposto, CallFissata, NonInTarget, Vinto, Perso.")] string? stage = null,
        [Description("Segmento libero (es. 'decisori', 'linkedin').")] string? segment = null,
        [Description("Stato email: DaReperire, Probabile, Consegnata, Verificata, Bounced, NonValida.")] string? emailStatus = null,
        [Description("Testo libero, cerca in azienda/nome/email.")] string? q = null,
        int page = 1,
        int pageSize = 25,
        [Description("Stato LinkedIn: NonInviato, InSospeso, Accettato, Bloccato, NonCollegabile.")] string? linkedInStatus = null,
        [Description("Fonte del contatto: LinkedIn, RicercaMail, Referral, Inbound.")] string? source = null,
        [Description("Owner/responsabile del contatto (testo esatto).")] string? owner = null,
        [Description("Chiave del verticale (es. 'cqs'), opzionale.")] string? verticalKey = null,
        [Description("Id (Guid) dell'azienda, opzionale.")] string? aziendaId = null,
        CancellationToken cancellationToken = default)
    {
        Guid? verticalId = null;
        if (!string.IsNullOrWhiteSpace(verticalKey))
        {
            var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
                ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");
            verticalId = vertical.Id;
        }
        Guid? aziendaIdValue = string.IsNullOrWhiteSpace(aziendaId) ? null : ParseGuidOrThrow(aziendaId);

        var query = new ContactSearchQuery(
            ParseEnum<Stage>(stage),
            segment,
            ParseEnum<EmailStatus>(emailStatus),
            q,
            page,
            pageSize,
            ParseEnum<LinkedInStatus>(linkedInStatus),
            ParseEnum<ContactSource>(source),
            owner,
            VerticalId: verticalId,
            AziendaId: aziendaIdValue);

        var result = await repository.SearchAsync(query, cancellationToken);

        return new McpContactSearchResultDto(
            result.TotalCount,
            result.Page,
            result.PageSize,
            result.Items.Select(ToSummary).ToList());
    }

    [McpServerTool(Name = "outreach_get"), Description("Dettaglio di un contatto (tutti i campi) + timeline completa delle attività.")]
    public static async Task<McpContactDetailDto> Get(
        IContactRepository repository,
        [Description("Id del contatto (Guid).")] string contactId,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        var contact = await repository.GetByIdAsync(id, includeActivities: true, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");
        return ToDetail(contact);
    }

    [McpServerTool(Name = "outreach_upsert_contact"), Description(
        "Crea un nuovo contatto (se contactId è omesso) o aggiorna i campi di uno esistente (se contactId è fornito). " +
        "Per accodare un invio usa outreach_queue_send, per cambiare stage usa outreach_set_stage.")]
    public static async Task<McpContactDetailDto> UpsertContact(
        IContactRepository repository,
        IUnitOfWork unitOfWork,
        IVerticalRepository verticalRepository,
        IAziendaRepository aziendaRepository,
        [Description("Id del contatto da aggiornare. Omesso → crea un nuovo contatto.")] string? contactId = null,
        [Description("Obbligatorio alla creazione.")] string? fullName = null,
        string? company = null,
        string? role = null,
        string? segment = null,
        [Description("Fonte: LinkedIn, RicercaMail, Referral, Inbound. Obbligatorio alla creazione.")] string? source = null,
        string? owner = null,
        string? phone = null,
        string? email = null,
        [Description("Fonte dell'email: Manuale, PatternDedotto, InfoContattoLinkedIn, HaRisposto, Bounce.")] string? emailSource = null,
        string? templateVariant = null,
        [Description("Chiave del verticale (es. 'cqs'), opzionale.")] string? verticalKey = null,
        [Description("Id (Guid) dell'azienda a cui collegare il contatto, opzionale — Company si allinea al nome dell'azienda.")] string? aziendaId = null,
        CancellationToken cancellationToken = default)
    {
        Contact contact;

        if (!string.IsNullOrWhiteSpace(contactId))
        {
            var id = ParseGuidOrThrow(contactId);
            contact = await repository.GetByIdAsync(id, includeActivities: false, cancellationToken)
                ?? throw new McpException($"Contatto {contactId} non trovato.");

            if (fullName is not null) contact.FullName = fullName;
            if (company is not null) contact.Company = company;
            if (role is not null) contact.Role = role;
            if (segment is not null) contact.Segment = segment;
            if (owner is not null) contact.Owner = owner;
            if (phone is not null) contact.Phone = phone;
            if (templateVariant is not null) contact.TemplateVariant = templateVariant;
            if (source is not null && Enum.TryParse<ContactSource>(source, true, out var src)) contact.Source = src;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(fullName))
            {
                throw new McpException("fullName è obbligatorio per creare un contatto.");
            }

            var sourceValue = ParseEnum<ContactSource>(source) ?? ContactSource.RicercaMail;
            contact = Contact.Create(company, fullName, role, segment, sourceValue, owner ?? "Alessandro");
            contact.Phone = phone;
            contact.TemplateVariant = templateVariant;
            await repository.AddAsync(contact, cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(email))
        {
            contact.UpdateEmail(email, ParseEnum<EmailSource>(emailSource) ?? contact.EmailSource ?? EmailSource.Manuale);
        }

        if (!string.IsNullOrWhiteSpace(verticalKey))
        {
            var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
                ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");
            contact.AssignToVertical(vertical.Id);
        }

        if (!string.IsNullOrWhiteSpace(aziendaId))
        {
            var azienda = await aziendaRepository.GetByIdAsync(VerticalMcpTools.ParseGuidOrThrow(aziendaId, nameof(aziendaId)), cancellationToken)
                ?? throw new McpException($"Azienda {aziendaId} non trovata.");
            contact.AssignToAzienda(azienda.Id, azienda.Name);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDetail(contact);
    }

    [McpServerTool(Name = "outreach_set_stage"), Description("Cambia lo stage della pipeline di un contatto (correzione manuale, non registra un'activity).")]
    public static async Task<McpContactSummaryDto> SetStage(
        IContactRepository repository,
        IUnitOfWork unitOfWork,
        string contactId,
        [Description("Nuovo stage: Nuovo, Contattato, Accettato, Risposto, CallFissata, NonInTarget, Vinto, Perso.")] string stage,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        if (!Enum.TryParse<Stage>(stage, true, out var stageValue))
        {
            throw new McpException($"stage '{stage}' non valido.");
        }

        var contact = await repository.GetByIdAsync(id, includeActivities: false, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");

        contact.SetStage(stageValue);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToSummary(contact);
    }

    [McpServerTool(Name = "outreach_record_call_outcome"), Description(
        "Registra l'esito di una call, in un'azione sola: aggiorna lo Stage a Vinto o Perso e registra " +
        "un'activity EsitoCall con la nota. Solo Vinto/Perso (niente stati intermedi), nota sempre obbligatoria.")]
    public static async Task<McpContactDetailDto> RecordCallOutcome(
        IContactRepository repository,
        IUnitOfWork unitOfWork,
        string contactId,
        [Description("Vinto o Perso — nessun altro valore accettato.")] string outcome,
        [Description("Cosa è stato detto, prossimo passo — obbligatoria.")] string note,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        if (!Enum.TryParse<Stage>(outcome, true, out var outcomeValue) || (outcomeValue != Stage.Vinto && outcomeValue != Stage.Perso))
        {
            throw new McpException($"outcome '{outcome}' non valido: deve essere Vinto o Perso.");
        }
        if (string.IsNullOrWhiteSpace(note))
        {
            throw new McpException("note è obbligatoria.");
        }

        var contact = await repository.GetByIdAsync(id, includeActivities: true, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");

        contact.RecordCallOutcome(outcomeValue, note);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDetail(contact);
    }

    [McpServerTool(Name = "outreach_update_fields"), Description(
        "Aggiorna campi generici di un contatto (azienda, ruolo, telefono, segmento, LinkedIn URL, owner, template, consenso, email, stato email). " +
        "Solo i campi passati vengono modificati.")]
    public static async Task<McpContactDetailDto> UpdateFields(
        IContactRepository repository,
        IUnitOfWork unitOfWork,
        string contactId,
        string? company = null,
        string? role = null,
        string? phone = null,
        string? segment = null,
        string? linkedInUrl = null,
        string? owner = null,
        string? templateKey = null,
        string? templateVariant = null,
        bool? consent = null,
        string? email = null,
        string? emailSource = null,
        [Description("Stato email: DaReperire, Probabile, Consegnata, Verificata, Bounced, NonValida. Usalo per marcare come Verificata un'email raccolta/confermata reale, distinguendola da una dedotta (Probabile) — rilevante per lo scheduling degli invii.")] string? emailStatus = null,
        [Description("Stato LinkedIn: NonInviato, InSospeso, Accettato, Bloccato, NonCollegabile. Usalo per correzioni manuali (es. Bloccato/NonCollegabile) — per InSospeso/Accettato registrati normalmente via outreach_add_activity.")] string? linkedInStatus = null,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        var contact = await repository.GetByIdAsync(id, includeActivities: false, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");

        if (company is not null) contact.Company = company;
        if (role is not null) contact.Role = role;
        if (phone is not null) contact.Phone = phone;
        if (segment is not null) contact.Segment = segment;
        if (linkedInUrl is not null) contact.LinkedInUrl = linkedInUrl;
        if (owner is not null) contact.Owner = owner;
        if (templateKey is not null) contact.TemplateKey = templateKey;
        if (templateVariant is not null) contact.TemplateVariant = templateVariant;
        if (consent.HasValue) contact.Consent = consent.Value;
        if (!string.IsNullOrWhiteSpace(email))
        {
            contact.UpdateEmail(email, ParseEnum<EmailSource>(emailSource) ?? contact.EmailSource ?? EmailSource.Manuale);
        }
        if (!string.IsNullOrWhiteSpace(emailStatus))
        {
            if (!Enum.TryParse<EmailStatus>(emailStatus, true, out var emailStatusValue))
            {
                throw new McpException($"emailStatus '{emailStatus}' non valido.");
            }
            contact.SetEmailStatus(emailStatusValue);
        }
        if (!string.IsNullOrWhiteSpace(linkedInStatus))
        {
            if (!Enum.TryParse<LinkedInStatus>(linkedInStatus, true, out var linkedInStatusValue))
            {
                throw new McpException($"linkedInStatus '{linkedInStatus}' non valido.");
            }
            contact.SetLinkedInStatus(linkedInStatusValue);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDetail(contact);
    }

    [McpServerTool(Name = "outreach_add_activity"), Description(
        "Registra un evento/nota nella timeline di un contatto (es. \"ha risposto: interessato, richiamare a settembre\"). " +
        "Usa timestamp per retrodatare un evento storico (import/riconciliazione) invece di registrarlo ad ora corrente.")]
    public static async Task<McpActivityDto> AddActivity(
        IActivityService activityService,
        IUnitOfWork unitOfWork,
        string contactId,
        [Description("Tipo: EmailInviata, EmailBounce, EmailRisposta, RichiestaLinkedIn, LinkedInAccettato, DmInviato, DmRisposta, CallFissata, Nota.")] string type,
        [Description("Canale: Email, LinkedIn, Phone, Manuale.")] string channel = "Manuale",
        [Description("Attore: Claude, Utente, Worker.")] string actor = "Claude",
        string? text = null,
        [Description("ISO 8601, opzionale — per retrodatare un evento storico. Omesso → ora corrente.")] DateTime? timestamp = null,
        [Description("Sentiment, opzionale (per EmailRisposta/DmRisposta): Positiva, Negativa, Neutra, Referral, NonRecapitabile.")] string? outcome = null,
        [Description("Template usato, opzionale (per EmailInviata).")] string? templateKey = null,
        [Description("Esito call, opzionale (per EsitoCall): Vinta, InCorso, Persa, Rimandata, NoShow.")] string? callEsito = null,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        if (!Enum.TryParse<ActivityType>(type, true, out var typeValue))
        {
            throw new McpException($"type '{type}' non valido.");
        }

        var channelValue = ParseEnum<ActivityChannel>(channel) ?? ActivityChannel.Manuale;
        var actorValue = ParseEnum<ActivityActor>(actor) ?? ActivityActor.Claude;
        var outcomeValue = ParseEnum<ActivityOutcome>(outcome);
        var callEsitoValue = ParseEnum<CallEsito>(callEsito);

        try
        {
            var activity = await activityService.AddActivityAsync(
                id, typeValue, channelValue, actorValue, text, timestamp, outcomeValue, templateKey, callEsitoValue,
                cancellationToken: cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return ToActivityDto(activity);
        }
        catch (InvalidOperationException ex)
        {
            throw new McpException(ex.Message, ex);
        }
    }

    [McpServerTool(Name = "outreach_record_reply"), Description(
        "Registra una risposta (DM o email) con sentiment in un colpo solo: aggiorna lo Stage a Risposto e registra l'activity corrispondente.")]
    public static async Task<McpContactDetailDto> RecordReply(
        IContactRepository repository,
        IUnitOfWork unitOfWork,
        string contactId,
        [Description("Canale: Email o LinkedIn (DM).")] string channel,
        [Description("Testo della risposta.")] string text,
        [Description("Sentiment: Positiva, Negativa, Neutra, Referral, NonRecapitabile.")] string? outcome = null,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        if (!Enum.TryParse<ActivityChannel>(channel, true, out var channelValue) || (channelValue != ActivityChannel.Email && channelValue != ActivityChannel.LinkedIn))
        {
            throw new McpException($"channel '{channel}' non valido: deve essere Email o LinkedIn.");
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new McpException("text è obbligatorio.");
        }

        var contact = await repository.GetByIdAsync(id, includeActivities: true, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");

        var outcomeValue = ParseEnum<ActivityOutcome>(outcome);
        if (channelValue == ActivityChannel.Email)
        {
            contact.RecordReply(text, outcomeValue);
        }
        else
        {
            contact.RegisterDmReply(text, outcomeValue);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDetail(contact);
    }

    [McpServerTool(Name = "outreach_record_call"), Description(
        "Fissa una call e/o ne registra l'esito granulare. Se esito è omesso, (ri)fissa solo la data. " +
        "Vinta/Persa chiudono la pipeline (Stage→Vinto/Perso); InCorso/Rimandata/NoShow la lasciano aperta.")]
    public static async Task<McpContactDetailDto> RecordCall(
        IContactRepository repository,
        IUnitOfWork unitOfWork,
        string contactId,
        [Description("ISO 8601, opzionale — data/ora della call.")] DateTime? scheduledAt = null,
        [Description("Esito: Vinta, InCorso, Persa, Rimandata, NoShow. Omesso → fissa/aggiorna solo la data.")] string? esito = null,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        var contact = await repository.GetByIdAsync(id, includeActivities: true, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");

        if (!string.IsNullOrWhiteSpace(esito))
        {
            if (!Enum.TryParse<CallEsito>(esito, true, out var esitoValue))
            {
                throw new McpException($"esito '{esito}' non valido.");
            }
            contact.RecordCallEsito(esitoValue, note);
        }
        else
        {
            contact.ScheduleCall(scheduledAt, note);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDetail(contact);
    }

    [McpServerTool(Name = "outreach_delete_activity"), Description(
        "Rimuove un'activity errata/duplicata dalla timeline. Distruttivo e irreversibile: usalo solo su eventi chiaramente sbagliati " +
        "(duplicati, test, dati errati) — per correggere un evento reale ma mal classificato usa outreach_reclassify_activity.")]
    public static async Task<McpDeleteResultDto> DeleteActivity(
        IActivityService activityService,
        IUnitOfWork unitOfWork,
        string activityId,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(activityId);
        try
        {
            await activityService.DeleteActivityAsync(id, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return new McpDeleteResultDto(true);
        }
        catch (InvalidOperationException ex)
        {
            throw new McpException(ex.Message, ex);
        }
    }

    [McpServerTool(Name = "outreach_reclassify_activity"), Description(
        "Corregge tipo/canale/sentiment/template/timestamp di un'activity esistente senza cancellarla e ricrearla " +
        "(es. una EmailRisposta arrivata su LinkedIn corretta in DmRisposta). Solo i campi passati vengono modificati.")]
    public static async Task<McpActivityDto> ReclassifyActivity(
        IActivityService activityService,
        IUnitOfWork unitOfWork,
        string activityId,
        [Description("Nuovo tipo, opzionale: EmailInviata, EmailBounce, EmailRisposta, RichiestaLinkedIn, LinkedInAccettato, DmInviato, DmRisposta, CallFissata, EsitoCall, Nota.")] string? type = null,
        [Description("Nuovo canale, opzionale: Email, LinkedIn, Phone, Manuale.")] string? channel = null,
        [Description("Nuovo sentiment, opzionale: Positiva, Negativa, Neutra, Referral, NonRecapitabile.")] string? outcome = null,
        [Description("Nuovo templateKey, opzionale.")] string? templateKey = null,
        [Description("ISO 8601, opzionale — nuovo timestamp.")] DateTime? timestamp = null,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(activityId);

        if (type is not null && !Enum.TryParse<ActivityType>(type, true, out _))
        {
            throw new McpException($"type '{type}' non valido.");
        }
        if (channel is not null && !Enum.TryParse<ActivityChannel>(channel, true, out _))
        {
            throw new McpException($"channel '{channel}' non valido.");
        }
        if (outcome is not null && !Enum.TryParse<ActivityOutcome>(outcome, true, out _))
        {
            throw new McpException($"outcome '{outcome}' non valido.");
        }

        try
        {
            var activity = await activityService.ReclassifyActivityAsync(
                id, ParseEnum<ActivityType>(type), ParseEnum<ActivityChannel>(channel), ParseEnum<ActivityOutcome>(outcome),
                templateKey, timestamp, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return ToActivityDto(activity);
        }
        catch (InvalidOperationException ex)
        {
            throw new McpException(ex.Message, ex);
        }
    }

    [McpServerTool(Name = "outreach_find_duplicates"), Description(
        "Elenca i probabili gruppi di contatti duplicati (stessa email reale, o stesso fullName+company) SENZA modificare nulla — " +
        "revisiona i gruppi prima di chiamare outreach_merge_contacts. Non fonde/cancella mai nulla da solo.")]
    public static async Task<McpFindDuplicatesResultDto> FindDuplicates(
        ContactDeduplicationService deduplicationService,
        CancellationToken cancellationToken = default)
    {
        var groups = await deduplicationService.FindDuplicateGroupsAsync(cancellationToken);
        return new McpFindDuplicatesResultDto(
            groups.Select(g => new McpDuplicateGroupDto(g.Contacts.Select(ToSummary).ToList(), g.SuggestedWinnerId)).ToList());
    }

    [McpServerTool(Name = "outreach_merge_contacts"), Description(
        "Unisce due contatti duplicati: sposta Activity/Reminder/SendJob/messaggi in ingresso da mergeId a keepId, poi elimina mergeId. " +
        "Distruttivo e irreversibile — chiamalo solo su una coppia già verificata (es. da outreach_find_duplicates o conferma esplicita), " +
        "mai indovinando un match da solo nome/azienda.")]
    public static async Task<McpMergeContactsResultDto> MergeContacts(
        ContactDeduplicationService deduplicationService,
        string keepId,
        string mergeId,
        CancellationToken cancellationToken = default)
    {
        var keep = ParseGuidOrThrow(keepId);
        var merge = ParseGuidOrThrow(mergeId);
        try
        {
            var result = await deduplicationService.MergeAsync(keep, merge, cancellationToken);
            return new McpMergeContactsResultDto(result.KeptId, result.RemovedId, result.RemovedFullName, result.RemovedCompany);
        }
        catch (InvalidOperationException ex)
        {
            throw new McpException(ex.Message, ex);
        }
    }

    [McpServerTool(Name = "outreach_list_activities"), Description(
        "Feed globale filtrabile delle activity su tutti i contatti (non un solo contatto) — per auditare (es. \"tutte le EmailRisposta su LinkedIn\") senza aprirli uno per uno. Paginato, più recenti prima.")]
    public static async Task<McpActivityFeedResultDto> ListActivities(
        IActivityService activityService,
        [Description("Tipo, opzionale: EmailInviata, EmailBounce, EmailRisposta, RichiestaLinkedIn, LinkedInAccettato, DmInviato, DmRisposta, CallFissata, EsitoCall, Nota.")] string? type = null,
        [Description("Attore, opzionale: Claude, Utente, Worker.")] string? actor = null,
        [Description("Canale, opzionale: Email, LinkedIn, Phone, Manuale.")] string? channel = null,
        [Description("Sentiment, opzionale: Positiva, Negativa, Neutra, Referral, NonRecapitabile.")] string? outcome = null,
        [Description("ISO 8601, opzionale — solo activity da questa data.")] DateTime? from = null,
        [Description("ISO 8601, opzionale — solo activity fino a questa data.")] DateTime? to = null,
        [Description("Id contatto, opzionale — per limitare a un solo contatto (equivalente alla timeline di outreach_get).")] string? contactId = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        Guid? contactIdValue = string.IsNullOrWhiteSpace(contactId) ? null : ParseGuidOrThrow(contactId);

        var result = await activityService.SearchAsync(
            ParseEnum<ActivityType>(type), ParseEnum<ActivityActor>(actor), ParseEnum<ActivityChannel>(channel), ParseEnum<ActivityOutcome>(outcome),
            from, to, contactIdValue, page, pageSize, cancellationToken);

        return new McpActivityFeedResultDto(
            result.TotalCount, result.Page, result.PageSize,
            result.Items.Select(a => new McpActivityFeedItemDto(
                a.Id, a.ContactId, a.Type.ToString(), a.Channel.ToString(), a.Actor.ToString(), a.Text, a.Timestamp,
                a.Outcome?.ToString(), a.TemplateKey, a.ScheduledAt, a.CallEsito?.ToString(), a.BounceType?.ToString())).ToList());
    }

    [McpServerTool(Name = "outreach_bulk_upsert"), Description(
        "Bulk di outreach_upsert_contact: crea o aggiorna in un colpo solo più contatti (import CSV/JSON). Match per contactId se presente, " +
        "altrimenti per email (esatta), altrimenti per fullName+company; se nessuno risolve crea un nuovo contatto (richiede fullName). " +
        "Idempotente — le righe che falliscono non bloccano le altre.")]
    public static async Task<McpBulkUpsertResultDto> BulkUpsert(
        IContactRepository repository,
        IUnitOfWork unitOfWork,
        IReadOnlyList<McpContactUpsertRow> rows,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<string>();
        var created = 0;
        var updated = 0;

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var label = $"riga {i + 1}";
            try
            {
                Contact? contact = null;
                if (!string.IsNullOrWhiteSpace(row.ContactId))
                {
                    var id = ParseGuidOrThrow(row.ContactId);
                    contact = await repository.GetByIdAsync(id, includeActivities: false, cancellationToken);
                    if (contact is null)
                    {
                        errors.Add($"{label}: contactId {row.ContactId} non trovato.");
                        continue;
                    }
                }
                else if (!string.IsNullOrWhiteSpace(row.Email))
                {
                    contact = await repository.FindByEmailAsync(row.Email, cancellationToken);
                }
                else if (!string.IsNullOrWhiteSpace(row.FullName))
                {
                    contact = await repository.FindByFullNameAndCompanyAsync(row.FullName, row.Company, cancellationToken);
                }

                if (contact is not null)
                {
                    if (row.FullName is not null) contact.FullName = row.FullName;
                    if (row.Company is not null) contact.Company = row.Company;
                    if (row.Role is not null) contact.Role = row.Role;
                    if (row.Segment is not null) contact.Segment = row.Segment;
                    if (row.Owner is not null) contact.Owner = row.Owner;
                    if (row.Phone is not null) contact.Phone = row.Phone;
                    if (row.TemplateVariant is not null) contact.TemplateVariant = row.TemplateVariant;
                    if (!string.IsNullOrWhiteSpace(row.Source) && Enum.TryParse<ContactSource>(row.Source, true, out var src)) contact.Source = src;
                    if (!string.IsNullOrWhiteSpace(row.Email))
                    {
                        contact.UpdateEmail(row.Email, ParseEnum<EmailSource>(row.EmailSource) ?? contact.EmailSource ?? EmailSource.Manuale);
                    }
                    updated++;
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(row.FullName))
                    {
                        errors.Add($"{label}: nessun contatto trovato e fullName mancante per crearne uno nuovo.");
                        continue;
                    }

                    var sourceValue = ParseEnum<ContactSource>(row.Source) ?? ContactSource.RicercaMail;
                    contact = Contact.Create(row.Company, row.FullName, row.Role, row.Segment, sourceValue, row.Owner ?? "Alessandro");
                    contact.Phone = row.Phone;
                    contact.TemplateVariant = row.TemplateVariant;
                    await repository.AddAsync(contact, cancellationToken);
                    if (!string.IsNullOrWhiteSpace(row.Email))
                    {
                        contact.UpdateEmail(row.Email, ParseEnum<EmailSource>(row.EmailSource) ?? EmailSource.Manuale);
                    }
                    created++;
                }
            }
            catch (McpException ex)
            {
                errors.Add($"{label}: {ex.Message}");
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new McpBulkUpsertResultDto(created, updated, errors.Count, errors);
    }

    [McpServerTool(Name = "outreach_delete_contact"), Description(
        "Rimuove definitivamente un contatto spazzatura/errato, con le sue Activity/Reminder/SendJob/messaggi in ingresso collegati. " +
        "Distruttivo e irreversibile — non esiste un archivio soft (nessun 'hard=false': è sempre una cancellazione reale). " +
        "Usalo solo su record chiaramente sbagliati (duplicati, test), mai per 'nascondere' un contatto reale ancora valido.")]
    public static async Task<McpDeleteResultDto> DeleteContact(
        IContactRepository repository,
        string contactId,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        _ = await repository.GetByIdAsync(id, includeActivities: false, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");

        await repository.RemoveWithDependentsAsync(id, cancellationToken);
        return new McpDeleteResultDto(true);
    }

    private static Guid ParseGuidOrThrow(string contactId) =>
        Guid.TryParse(contactId, out var id) ? id : throw new McpException($"contactId '{contactId}' non è un Guid valido.");

    internal static McpContactSummaryDto ToSummary(Contact c) => new(
        c.Id, c.Company, c.FullName, c.Role, c.Email,
        c.EmailStatus.ToString(), c.Stage.ToString(), c.Segment, c.Phone,
        c.LinkedInStatus.ToString(), c.Owner, c.UpdatedAt);

    internal static McpContactDetailDto ToDetail(Contact c) => new(
        c.Id, c.Company, c.FullName, c.Role, c.Email,
        c.EmailStatus.ToString(), c.EmailSource?.ToString(), c.Phone, c.Source.ToString(), c.Segment,
        c.Stage.ToString(), c.LinkedInUrl, c.LinkedInStatus.ToString(), c.DmSent, c.DmSentAt,
        c.Owner, c.TemplateKey, c.TemplateVariant, c.Consent, c.Unsubscribed,
        c.CreatedAt, c.UpdatedAt,
        c.Activities.OrderByDescending(a => a.Timestamp).Select(ToActivityDto).ToList());

    internal static McpActivityDto ToActivityDto(Activity a) => new(
        a.Id, a.Type.ToString(), a.Channel.ToString(), a.Actor.ToString(), a.Text, a.Timestamp,
        a.Outcome?.ToString(), a.TemplateKey, a.ScheduledAt, a.CallEsito?.ToString(), a.BounceType?.ToString());

    internal static TEnum? ParseEnum<TEnum>(string? token) where TEnum : struct, Enum =>
        !string.IsNullOrWhiteSpace(token) && Enum.TryParse<TEnum>(token, true, out var value) ? value : null;
}
