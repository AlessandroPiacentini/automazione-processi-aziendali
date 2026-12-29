using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

public class EmailTemplate
{
    public Guid Id { get; private set; }
    public string Key { get; private set; } = string.Empty;
    public string Subject { get; private set; } = string.Empty;
    public string HtmlBody { get; private set; } = string.Empty;
    public string Segment { get; private set; } = string.Empty;
    public TemplateVariant Variant { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }
    /// <summary>Nullable: i template legacy non hanno verticale, come Contact.VerticalId.</summary>
    public Guid? VerticalId { get; private set; }
    /// <summary>La MessageTemplateVersion oggi in uso per gli invii — null finché il backfill (`--backfill-template-versions`) non gira.</summary>
    public Guid? ActiveVersionId { get; private set; }

    private EmailTemplate()
    {
    }

    public static EmailTemplate Create(string key, string subject, string htmlBody, string segment, TemplateVariant variant)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(htmlBody);

        var now = DateTime.UtcNow;
        return new EmailTemplate
        {
            Id = Guid.NewGuid(),
            Key = key,
            Subject = subject,
            HtmlBody = htmlBody,
            Segment = segment,
            Variant = variant,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public void Update(string subject, string htmlBody, string segment, TemplateVariant variant)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(htmlBody);

        Subject = subject;
        HtmlBody = htmlBody;
        Segment = segment;
        Variant = variant;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>Backfill (idempotente: chiamato solo su template con ActiveVersionId ancora nullo) — collega la versione champion appena generata.</summary>
    public void SetActiveVersion(Guid activeVersionId)
    {
        ActiveVersionId = activeVersionId;
        UpdatedAt = DateTime.UtcNow;
    }

    public void AssignVertical(Guid? verticalId)
    {
        VerticalId = verticalId;
        UpdatedAt = DateTime.UtcNow;
    }
}
