using System.ComponentModel;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Mailing;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

[McpServerToolType]
public static class CampaignMcpTools
{
    [McpServerTool(Name = "outreach_list_templates"), Description("Elenca i template email disponibili (key, oggetto, segmento, variante).")]
    public static async Task<IReadOnlyList<McpTemplateSummaryDto>> ListTemplates(ITemplateRepository repository, CancellationToken cancellationToken = default)
    {
        var templates = await repository.GetAllAsync(cancellationToken);
        return templates.Select(ToSummary).ToList();
    }

    [McpServerTool(Name = "outreach_upsert_template"), Description(
        "Crea o aggiorna (per key) un template email. Segnaposto supportati nel corpo: {{FullName}}, {{Company}}, {{Role}}, {{Saluto}}.")]
    public static async Task<McpTemplateSummaryDto> UpsertTemplate(
        ITemplateRepository repository,
        IUnitOfWork unitOfWork,
        string key,
        string subject,
        string htmlBody,
        string? segment = null,
        [Description("Variante: Vertici, Operations, It.")] string variant = "Vertici",
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(htmlBody))
        {
            throw new McpException("key, subject e htmlBody sono obbligatori.");
        }

        if (!Enum.TryParse<TemplateVariant>(variant, true, out var variantValue))
        {
            throw new McpException($"variant '{variant}' non valido.");
        }

        var existing = await repository.GetByKeyAsync(key, cancellationToken);
        if (existing is null)
        {
            var template = EmailTemplate.Create(key, subject, htmlBody, segment ?? string.Empty, variantValue);
            await repository.AddAsync(template, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return ToSummary(template);
        }

        existing.Update(subject, htmlBody, segment ?? string.Empty, variantValue);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToSummary(existing);
    }

    [McpServerTool(Name = "outreach_queue_send"), Description(
        "Accoda un invio email per un contatto. NON invia: mette solo in coda (SendJob), il Worker esegue " +
        "gli invii veri rispettando il tetto giornaliero e i delay di warm-up. Idempotente (G12): un secondo " +
        "accodamento identico (stessa chiave, esplicita o calcolata) restituisce il job già esistente, non ne crea un altro.")]
    public static async Task<McpQueueSendResultDto> QueueSend(
        IContactRepository contactRepository,
        ISendJobQueue queue,
        string contactId,
        string templateKey,
        [Description("ISO 8601, opzionale — default subito (ma il Worker applica comunque i suoi limiti).")] DateTime? scheduledAt = null,
        [Description("Se omessa, calcolata come {contactId}:{templateKey}:0:{yyyyMMdd} (0 = nessun motore di sequenza ancora) — stesso contatto/template/giorno non produce due job.")] string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(contactId, out var id))
        {
            throw new McpException($"contactId '{contactId}' non è un Guid valido.");
        }

        if (string.IsNullOrWhiteSpace(templateKey))
        {
            throw new McpException("templateKey è obbligatorio.");
        }

        var contact = await contactRepository.GetByIdAsync(id, includeActivities: false, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");

        if (contact.Unsubscribed)
        {
            throw new McpException("Contatto disiscritto: impossibile accodare un invio.");
        }

        // EnqueueIdempotentAsync salva già internamente (una IdempotencyKey valorizzata richiede una
        // risposta autorevole dal DB, vedi ISendJobQueue) — nessun UnitOfWork.SaveChangesAsync qui,
        // sarebbe un giro a vuoto ridondante.
        var effectiveKey = string.IsNullOrWhiteSpace(idempotencyKey) ? BuildIdempotencyKey(id, templateKey, DateTime.UtcNow) : idempotencyKey;
        var job = SendJob.Create(id, templateKey, scheduledAt, idempotencyKey: effectiveKey);
        var (persisted, created) = await queue.EnqueueIdempotentAsync(job, cancellationToken);

        return new McpQueueSendResultDto(persisted.Id, persisted.ContactId, persisted.TemplateKey, persisted.Status.ToString(), persisted.ScheduledAt, created, persisted.IdempotencyKey);
    }

    /// <summary>Formato: {contactId}:{templateKey}:{sequenceStepOrder|0}:{yyyyMMdd}. Qui è sempre 0: il motore di sequenza usa chiavi proprie (seq:{enrollmentId}:{passo}).</summary>
    private static string BuildIdempotencyKey(Guid contactId, string templateKey, DateTime utcNow) =>
        $"{contactId}:{templateKey}:0:{utcNow:yyyyMMdd}";

    [McpServerTool(Name = "outreach_stats"), Description("Numeri della campagna: contatti per stage/stato email/fonte, email inviate, bounce, risposte, contatti \"da scrivere\" (email valida, nessun invio fatto o già in coda, stage ancora lavorabile — stessa lista del saved filter DaScrivere in Contatti).")]
    public static async Task<McpCampaignStatsDto> Stats(IStatsService statsService, CancellationToken cancellationToken = default)
    {
        var stats = await statsService.GetStatsAsync(cancellationToken);
        return new McpCampaignStatsDto(
            stats.TotalContacts,
            stats.ByStage.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
            stats.ByEmailStatus.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
            stats.EmailsSent,
            stats.Bounces,
            stats.Replies,
            stats.BySource.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
            stats.ContactsWithEmailNeverSent,
            stats.QuarantinedDomains);
    }

    [McpServerTool(Name = "outreach_list_sendjobs"), Description("Vede la coda invii (InCoda/Inviata/Fallita), più recenti per primi.")]
    public static async Task<IReadOnlyList<McpSendJobResultDto>> ListSendJobs(
        ISendJobQueue queue,
        [Description("Filtra per stato: InCoda, Inviata, Fallita. Omesso → tutti.")] string? status = null,
        int maxCount = 50,
        CancellationToken cancellationToken = default)
    {
        var statusValue = ContactMcpTools.ParseEnum<SendStatus>(status);
        var jobs = await queue.GetRecentAsync(statusValue.HasValue ? maxCount * 4 : maxCount, cancellationToken);
        var filtered = statusValue.HasValue ? jobs.Where(j => j.Status == statusValue.Value) : jobs;
        return filtered.Take(maxCount).Select(j => new McpSendJobResultDto(j.Id, j.ContactId, j.TemplateKey, j.Status.ToString(), j.ScheduledAt)).ToList();
    }

    [McpServerTool(Name = "outreach_read_inbound"), Description("Legge i messaggi IMAP grezzi già acquisiti (bounce/risposte), opzionalmente filtrati per contatto — per audit/debug.")]
    public static async Task<IReadOnlyList<McpInboundMessageDto>> ReadInbound(
        IInboundMessageRepository repository,
        string? contactId = null,
        int maxCount = 50,
        CancellationToken cancellationToken = default)
    {
        Guid? id = string.IsNullOrWhiteSpace(contactId) ? null : Guid.TryParse(contactId, out var parsed) ? parsed : throw new McpException($"contactId '{contactId}' non è un Guid valido.");
        var messages = await repository.GetRecentAsync(id, maxCount, cancellationToken);
        return messages.Select(m => new McpInboundMessageDto(m.Id, m.ContactId, m.FromAddress, m.Subject, m.Type.ToString(), m.ReceivedAt, m.RawContent)).ToList();
    }

    [McpServerTool(Name = "outreach_analytics"), Description(
        "Numeri di funnel per canale (DM/Email: inviati, risposte, positive, referral, call) e rendimento per template email. Positive conta solo l'esito Positiva; Referral (segnalazioni) è un conteggio separato, non incluso in Positive. Derivati dalle activity, sempre coerenti coi dati reali.")]
    public static async Task<McpAnalyticsDto> Analytics(
        IAnalyticsService analyticsService,
        [Description("ISO 8601, opzionale — solo activity da questa data.")] DateTime? from = null,
        [Description("ISO 8601, opzionale — solo activity fino a questa data.")] DateTime? to = null,
        string? segment = null,
        CancellationToken cancellationToken = default)
    {
        var result = await analyticsService.GetAnalyticsAsync(from, to, segment, cancellationToken);
        return new McpAnalyticsDto(
            new McpChannelFunnelDto(result.DmFunnel.Sent, result.DmFunnel.ContactsReached, result.DmFunnel.Replies, result.DmFunnel.Positive, result.DmFunnel.Referrals, result.DmFunnel.Calls),
            new McpChannelFunnelDto(result.MailFunnel.Sent, result.MailFunnel.ContactsReached, result.MailFunnel.Replies, result.MailFunnel.Positive, result.MailFunnel.Referrals, result.MailFunnel.Calls),
            result.ByTemplate.Select(t => new McpTemplatePerformanceDto(t.TemplateKey, t.Sent, t.Replies, t.Positive, t.Referrals, t.Calls, t.ResponseRate, t.PositiveRate)).ToList());
    }

    [McpServerTool(Name = "outreach_record_send"), Description(
        "Registra un invio email GIA' AVVENUTO fuori dal Worker (es. campagna fatta con un altro mail-sender): " +
        "crea l'activity EmailInviata retrodatata a sentAt (NON invia nulla), aggiorna EmailStatus e, se deliveryStatus=Bounced, " +
        "crea anche un'activity EmailBounce con bounceReason.")]
    public static async Task<McpRecordSendResultDto> RecordSend(
        IContactRepository contactRepository,
        IActivityService activityService,
        IUnitOfWork unitOfWork,
        string contactId,
        string templateKey,
        [Description("ISO 8601 — quando l'invio è realmente avvenuto.")] DateTime sentAt,
        [Description("Stato risultante: Consegnata, Probabile, Bounced, Verificata, NonValida.")] string deliveryStatus,
        [Description("Obbligatorio se deliveryStatus=Bounced.")] string? bounceReason = null,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        var contact = await contactRepository.GetByIdAsync(id, includeActivities: false, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");

        var (activityId, bounceActivityId) = await RecordSendCore(activityService, contact, templateKey, sentAt, deliveryStatus, bounceReason, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new McpRecordSendResultDto(contact.Id, templateKey, sentAt, contact.EmailStatus.ToString(), activityId, bounceActivityId);
    }

    [McpServerTool(Name = "outreach_import_sends"), Description(
        "Bulk di outreach_record_send: importa in un colpo una riconciliazione di invii storici già avvenuti. " +
        "Ogni riga deve indicare contactId oppure email (match esatto, mai per nome/azienda) — le righe che non risolvono un contatto univoco falliscono singolarmente senza bloccare le altre.")]
    public static async Task<McpImportSendsResultDto> ImportSends(
        IContactRepository contactRepository,
        IActivityService activityService,
        IUnitOfWork unitOfWork,
        IReadOnlyList<McpSendImportRow> rows,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<string>();
        var imported = 0;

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
                    contact = await contactRepository.GetByIdAsync(id, includeActivities: false, cancellationToken);
                    label = $"riga {i + 1} (contactId {row.ContactId})";
                }
                else if (!string.IsNullOrWhiteSpace(row.Email))
                {
                    contact = await contactRepository.FindByEmailAsync(row.Email, cancellationToken);
                    label = $"riga {i + 1} (email {row.Email})";
                }
                else
                {
                    errors.Add($"{label}: contactId o email obbligatorio.");
                    continue;
                }

                if (contact is null)
                {
                    errors.Add($"{label}: contatto non trovato.");
                    continue;
                }

                await RecordSendCore(activityService, contact, row.TemplateKey, row.SentAt, row.DeliveryStatus, row.BounceReason, cancellationToken);
                imported++;
            }
            catch (McpException ex)
            {
                errors.Add($"{label}: {ex.Message}");
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new McpImportSendsResultDto(imported, errors.Count, errors);
    }

    [McpServerTool(Name = "outreach_get_template"), Description("Corpo completo di un template (outreach_list_templates dà solo i metadati).")]
    public static async Task<McpTemplateDetailDto> GetTemplate(
        ITemplateRepository repository,
        string key,
        CancellationToken cancellationToken = default)
    {
        var template = await repository.GetByKeyAsync(key, cancellationToken)
            ?? throw new McpException($"Template '{key}' non trovato.");
        return new McpTemplateDetailDto(template.Key, template.Subject, template.HtmlBody, template.Segment, template.Variant.ToString(), template.CreatedAt, template.UpdatedAt);
    }

    [McpServerTool(Name = "outreach_delete_template"), Description(
        "Rimuove un template. Contact.TemplateKey/SendJob.TemplateKey non sono FK (stringhe libere): un template usato da invii storici resta " +
        "referenziato per chiave anche dopo la cancellazione, senza errori ma anche senza più un corpo recuperabile — usalo solo su template non più in uso.")]
    public static async Task<McpDeleteResultDto> DeleteTemplate(
        ITemplateRepository repository,
        IUnitOfWork unitOfWork,
        string key,
        CancellationToken cancellationToken = default)
    {
        var template = await repository.GetByKeyAsync(key, cancellationToken)
            ?? throw new McpException($"Template '{key}' non trovato.");
        repository.Remove(template);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new McpDeleteResultDto(true);
    }

    [McpServerTool(Name = "outreach_render_preview"), Description(
        "Ritorna l'HTML/testo realmente renderizzato di un template per un contatto specifico (segnaposto sostituiti, footer di disiscrizione incluso) " +
        "— per rileggere una mail prima di inviarla. Non invia nulla.")]
    public static async Task<McpRenderedEmailDto> RenderPreview(
        IContactRepository contactRepository,
        ITemplateRepository templateRepository,
        IConfiguration configuration,
        string contactId,
        string templateKey,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        var contact = await contactRepository.GetByIdAsync(id, includeActivities: false, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");
        var template = await templateRepository.GetByKeyAsync(templateKey, cancellationToken)
            ?? throw new McpException($"Template '{templateKey}' non trovato.");

        var publicBaseUrl = (configuration["Outreach:Worker:PublicBaseUrl"] ?? "https://crm.example.com").TrimEnd('/');
        var unsubscribeUrl = $"{publicBaseUrl}/unsubscribe/{contact.Id}";
        var rendered = TemplateRenderer.Render(template, contact, unsubscribeUrl);

        return new McpRenderedEmailDto(rendered.Subject, rendered.HtmlBody, rendered.PlainTextBody);
    }

    [McpServerTool(Name = "outreach_retry_send"), Description(
        "Ri-accoda un invio per un contatto il cui invio precedente è fallito/bounced, opzionalmente correggendo l'indirizzo email prima di riprovare " +
        "(es. dominio sbagliato). NON invia nulla: accoda solo, come outreach_queue_send.")]
    public static async Task<McpSendJobResultDto> RetrySend(
        IContactRepository contactRepository,
        ISendJobQueue queue,
        IUnitOfWork unitOfWork,
        string contactId,
        [Description("Se fornito, sostituisce l'email del contatto prima di riaccodare.")] string? newEmail = null,
        [Description("Se omesso, usa l'ultimo templateKey noto sul contatto.")] string? templateKey = null,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        var contact = await contactRepository.GetByIdAsync(id, includeActivities: false, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");

        if (!string.IsNullOrWhiteSpace(newEmail))
        {
            contact.UpdateEmail(newEmail, EmailSource.Manuale);
            if (contact.EmailStatus is EmailStatus.Bounced or EmailStatus.NonValida)
            {
                contact.SetEmailStatus(EmailStatus.Probabile);
            }
        }

        var effectiveTemplateKey = templateKey ?? contact.TemplateKey;
        if (string.IsNullOrWhiteSpace(effectiveTemplateKey))
        {
            throw new McpException("templateKey obbligatorio: il contatto non ha un templateKey precedente noto.");
        }
        if (contact.Unsubscribed)
        {
            throw new McpException("Contatto disiscritto: impossibile accodare un invio.");
        }

        var job = SendJob.Create(id, effectiveTemplateKey);
        await queue.EnqueueAsync(job, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new McpSendJobResultDto(job.Id, job.ContactId, job.TemplateKey, job.Status.ToString(), job.ScheduledAt);
    }

    [McpServerTool(Name = "outreach_cancel_sendjob"), Description("Annulla un invio ancora in coda (InCoda) — non ha effetto su invii già inviati o falliti.")]
    public static async Task<McpSendJobResultDto> CancelSendJob(
        ISendJobQueue queue,
        IUnitOfWork unitOfWork,
        string jobId,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(jobId);
        var job = await queue.GetByIdAsync(id, cancellationToken)
            ?? throw new McpException($"SendJob {jobId} non trovato.");

        try
        {
            job.Cancel();
        }
        catch (InvalidOperationException ex)
        {
            throw new McpException(ex.Message, ex);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new McpSendJobResultDto(job.Id, job.ContactId, job.TemplateKey, job.Status.ToString(), job.ScheduledAt);
    }

    [McpServerTool(Name = "outreach_link_inbound"), Description(
        "Aggancia un messaggio in ingresso già acquisito al contatto giusto e, opzionalmente, lo riclassifica (Bounce/Reply/Unknown) — utile quando " +
        "un prospect risponde da un indirizzo diverso da quello a cui è stato inviato. Aggiorna solo il messaggio (audit): non registra da solo una " +
        "risposta/bounce sul contatto — usa anche outreach_record_reply o outreach_add_activity se serve pure quello.")]
    public static async Task<McpInboundMessageDto> LinkInbound(
        IInboundMessageRepository repository,
        IContactRepository contactRepository,
        IUnitOfWork unitOfWork,
        string inboundId,
        string contactId,
        [Description("Nuova classificazione, opzionale: Bounce, Reply, Unknown.")] string? classifyAs = null,
        CancellationToken cancellationToken = default)
    {
        var messageId = ParseGuidOrThrow(inboundId);
        var contactGuid = ParseGuidOrThrow(contactId);

        var message = await repository.GetByIdAsync(messageId, cancellationToken)
            ?? throw new McpException($"Messaggio {inboundId} non trovato.");
        var contact = await contactRepository.GetByIdAsync(contactGuid, includeActivities: false, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");

        message.LinkToContact(contact.Id);
        if (!string.IsNullOrWhiteSpace(classifyAs))
        {
            if (!Enum.TryParse<InboundMessageType>(classifyAs, true, out var typeValue))
            {
                throw new McpException($"classifyAs '{classifyAs}' non valido.");
            }
            message.SetType(typeValue);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new McpInboundMessageDto(message.Id, message.ContactId, message.FromAddress, message.Subject, message.Type.ToString(), message.ReceivedAt, message.RawContent);
    }

    private static async Task<(Guid ActivityId, Guid? BounceActivityId)> RecordSendCore(
        IActivityService activityService, Contact contact, string templateKey, DateTime sentAt,
        string deliveryStatus, string? bounceReason, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(templateKey))
        {
            throw new McpException("templateKey è obbligatorio.");
        }
        if (!Enum.TryParse<EmailStatus>(deliveryStatus, true, out var statusValue))
        {
            throw new McpException($"deliveryStatus '{deliveryStatus}' non valido.");
        }

        var sendActivity = await activityService.AddActivityAsync(
            contact.Id, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Utente,
            $"Template: {templateKey}", timestamp: sentAt, templateKey: templateKey, cancellationToken: cancellationToken);

        contact.TemplateKey = templateKey;
        contact.SetEmailStatus(statusValue);

        Guid? bounceActivityId = null;
        if (statusValue == EmailStatus.Bounced)
        {
            var bounceActivity = await activityService.AddActivityAsync(
                contact.Id, ActivityType.EmailBounce, ActivityChannel.Email, ActivityActor.Utente,
                bounceReason, timestamp: sentAt, cancellationToken: cancellationToken);
            bounceActivityId = bounceActivity.Id;
        }

        return (sendActivity.Id, bounceActivityId);
    }

    private static Guid ParseGuidOrThrow(string contactId) =>
        Guid.TryParse(contactId, out var id) ? id : throw new McpException($"contactId '{contactId}' non è un Guid valido.");

    private static McpTemplateSummaryDto ToSummary(EmailTemplate t) =>
        new(t.Key, t.Subject, t.Segment, t.Variant.ToString(), t.CreatedAt, t.UpdatedAt);
}
