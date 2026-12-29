using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

/// <summary>Coda di invio consumata dal Worker, che applica cap giornaliero e delay.</summary>
public class SendJob
{
    public Guid Id { get; private set; }
    public Guid ContactId { get; private set; }
    public string TemplateKey { get; private set; } = string.Empty;
    public SendStatus Status { get; private set; } = SendStatus.InCoda;
    public DateTime ScheduledAt { get; private set; }
    public DateTime? SentAt { get; private set; }
    public string? Error { get; private set; }
    /// <summary>Necessario per ordinare cronologicamente gli invii falliti (rilevamento anomalie: fallimenti SMTP consecutivi), non previsto dallo schema originale (che aveva solo SentAt per i successi).</summary>
    public DateTime? FailedAt { get; private set; }
    /// <summary>La decisione (Writer) che ha prodotto questo invio.</summary>
    public Guid? DecisionId { get; private set; }
    /// <summary>Nome del guard-rail che ha bloccato l'ultimo tentativo — es. "PerDomainWeeklyCap". Non un fallimento: il job resta InCoda, si riprova al giro successivo.</summary>
    public string? LastBlockedBy { get; private set; }
    public DateTime? LastBlockedAt { get; private set; }
    /// <summary>G12 — UNIQUE quando valorizzata. Nullable: solo i chiamanti che vogliono la garanzia di idempotenza (oggi outreach_queue_send) la impostano; i job creati altrove (UI, retry) restano senza, comportamento invariato.</summary>
    public string? IdempotencyKey { get; private set; }
    /// <summary>Da quale iscrizione a sequenza nasce questo invio; null per gli invii non generati dal motore di sequenza (accodamento manuale, MCP diretto).</summary>
    public Guid? EnrollmentId { get; private set; }
    /// <summary>Valorizzato solo insieme a EnrollmentId — l'Order del SequenceStep che ha prodotto questo invio.</summary>
    public int? SequenceStepOrder { get; private set; }

    private SendJob()
    {
    }

    public static SendJob Create(
        Guid contactId, string templateKey, DateTime? scheduledAt = null, Guid? decisionId = null, string? idempotencyKey = null,
        Guid? enrollmentId = null, int? sequenceStepOrder = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateKey);

        return new SendJob
        {
            Id = Guid.NewGuid(),
            ContactId = contactId,
            TemplateKey = templateKey,
            ScheduledAt = scheduledAt ?? DateTime.UtcNow,
            Status = SendStatus.InCoda,
            DecisionId = decisionId,
            IdempotencyKey = idempotencyKey,
            EnrollmentId = enrollmentId,
            SequenceStepOrder = sequenceStepOrder
        };
    }

    public void MarkSent()
    {
        Status = SendStatus.Inviata;
        SentAt = DateTime.UtcNow;
        Error = null;
    }

    public void MarkFailed(string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Status = SendStatus.Fallita;
        Error = error;
        FailedAt = DateTime.UtcNow;
    }

    /// <summary>Bloccato da un guard-rail: resta InCoda, non fallisce — solo un motivo irrecuperabile (email non valida, contatto disiscritto) usa <see cref="MarkFailed"/>.</summary>
    public void MarkBlocked(string blockedBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blockedBy);
        LastBlockedBy = blockedBy;
        LastBlockedAt = DateTime.UtcNow;
    }

    /// <summary>outreach_cancel_sendjob — solo un invio ancora InCoda può essere annullato, uno già inviato/fallito è già chiuso.</summary>
    public void Cancel()
    {
        if (Status != SendStatus.InCoda)
        {
            throw new InvalidOperationException($"Solo un invio InCoda può essere annullato (stato attuale: {Status}).");
        }
        Status = SendStatus.Annullata;
    }
}
