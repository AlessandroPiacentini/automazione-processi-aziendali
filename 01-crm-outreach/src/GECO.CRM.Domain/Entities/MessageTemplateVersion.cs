using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Champion/challenger. Asse ortogonale a <see cref="TemplateVariant"/> (che resta
/// l'asse del destinatario): <see cref="ExperimentArm"/> descrive quale ipotesi di copy stiamo
/// testando, non a chi parliamo. Mai in-place: una nuova variante è sempre una nuova riga con
/// <see cref="Version"/> incrementata, la precedente non viene toccata.
/// </summary>
public class MessageTemplateVersion
{
    public Guid Id { get; private set; }
    public Guid? VerticalId { get; private set; }
    public string TemplateKey { get; private set; } = string.Empty;
    public int Version { get; private set; }
    /// <summary>"champion" | "challenger-a" | "challenger-b" — stringa libera, non un enum chiuso (nuovi bracci non richiedono una migrazione).</summary>
    public string ExperimentArm { get; private set; } = string.Empty;
    public string Subject { get; private set; } = string.Empty;
    public string HtmlBody { get; private set; } = string.Empty;
    public string? AngleId { get; private set; }
    public string ChangeReason { get; private set; } = string.Empty;
    public TemplateArmStatus Status { get; private set; } = TemplateArmStatus.Attivo;
    /// <summary>Denormalizzato, cache di lettura — la verità resta nelle Activity (Domain.Experiments.MessageTemplateVersionCounters la ricalcola).</summary>
    public int SendsCount { get; private set; }
    public int RepliesCount { get; private set; }
    public int PositiveRepliesCount { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? PromotedAt { get; private set; }

    private MessageTemplateVersion()
    {
    }

    public static MessageTemplateVersion Create(
        Guid? verticalId, string templateKey, int version, string experimentArm,
        string subject, string htmlBody, string? angleId, string changeReason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(experimentArm);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(htmlBody);
        ArgumentException.ThrowIfNullOrWhiteSpace(changeReason);
        if (version < 1)
        {
            throw new ArgumentException("La versione deve essere >= 1.", nameof(version));
        }

        return new MessageTemplateVersion
        {
            Id = Guid.NewGuid(),
            VerticalId = verticalId,
            TemplateKey = templateKey,
            Version = version,
            ExperimentArm = experimentArm,
            Subject = subject,
            HtmlBody = htmlBody,
            AngleId = angleId,
            ChangeReason = changeReason,
            Status = TemplateArmStatus.Attivo,
            CreatedAt = DateTime.UtcNow
        };
    }

    public void IncrementSends() => SendsCount++;

    /// <summary>Chiamato quando una risposta viene attribuita a questo braccio — vedi Domain.Experiments.MessageTemplateVersionCounters per l'attribuzione esatta.</summary>
    public void RecordReply(bool positive)
    {
        RepliesCount++;
        if (positive)
        {
            PositiveRepliesCount++;
        }
    }

    /// <summary>Promozione a campione: il vecchio campione va marcato Perdente dal chiamante (MarkLosing), mai cancellato.</summary>
    public void Promote()
    {
        if (Status != TemplateArmStatus.Attivo)
        {
            throw new InvalidOperationException($"Solo un braccio Attivo può essere promosso (stato attuale: {Status}).");
        }
        Status = TemplateArmStatus.Vincitore;
        PromotedAt = DateTime.UtcNow;
    }

    public void MarkLosing()
    {
        if (Status == TemplateArmStatus.Vincitore)
        {
            throw new InvalidOperationException("Un braccio Vincitore non può diventare Perdente.");
        }
        Status = TemplateArmStatus.Perdente;
    }

    public void Retire()
    {
        if (Status == TemplateArmStatus.Vincitore)
        {
            throw new InvalidOperationException("Un braccio Vincitore non può essere ritirato.");
        }
        Status = TemplateArmStatus.Ritirato;
    }
}
