using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Bounce/risposta grezza letta da IMAP, per audit e per correlazione idempotente al Contact
/// (via <see cref="ImapMessageId"/>/<see cref="ImapUid"/> — un messaggio non va riprocessato).
/// </summary>
public class InboundMessage
{
    public Guid Id { get; private set; }
    public Guid? ContactId { get; private set; }
    public string FromAddress { get; private set; } = string.Empty;
    public string? Subject { get; private set; }
    public string RawContent { get; private set; } = string.Empty;
    public InboundMessageType Type { get; private set; }
    public string? ImapMessageId { get; private set; }
    public uint? ImapUid { get; private set; }
    public DateTime ReceivedAt { get; private set; }
    public DateTime ProcessedAt { get; private set; }

    private InboundMessage()
    {
    }

    public static InboundMessage Create(
        string fromAddress,
        string rawContent,
        InboundMessageType type,
        DateTime receivedAt,
        Guid? contactId = null,
        string? subject = null,
        string? imapMessageId = null,
        uint? imapUid = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fromAddress);
        ArgumentException.ThrowIfNullOrWhiteSpace(rawContent);

        return new InboundMessage
        {
            Id = Guid.NewGuid(),
            ContactId = contactId,
            FromAddress = fromAddress,
            Subject = subject,
            RawContent = rawContent,
            Type = type,
            ImapMessageId = imapMessageId,
            ImapUid = imapUid,
            ReceivedAt = receivedAt,
            ProcessedAt = DateTime.UtcNow
        };
    }

    public void LinkToContact(Guid contactId) => ContactId = contactId;

    /// <summary>Riclassificazione manuale (outreach_link_inbound) — es. un DSN mal riconosciuto come Reply corretto in Bounce.</summary>
    public void SetType(InboundMessageType type) => Type = type;
}
