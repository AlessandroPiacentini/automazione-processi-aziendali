using GECO.CRM.Domain.Verification;

namespace GECO.CRM.Domain.Entities;

/// <summary>Una riga per email (normalizzata lowercase), aggiornata in place: non uno storico delle verifiche, solo l'ultimo esito, con TTL di 90gg applicato a lettura da chi consuma questa tabella.</summary>
public class EmailVerificationCache
{
    public Guid Id { get; private set; }
    public string Email { get; private set; } = string.Empty;
    public EmailVerificationStatus Status { get; private set; }
    public string? Detail { get; private set; }
    public string Provider { get; private set; } = string.Empty;
    public DateTime CheckedAt { get; private set; }

    private EmailVerificationCache()
    {
    }

    public static EmailVerificationCache Create(string email, EmailVerificationStatus status, string? detail, string provider, DateTime checkedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);

        return new EmailVerificationCache
        {
            Id = Guid.NewGuid(),
            Email = email.Trim().ToLowerInvariant(),
            Status = status,
            Detail = detail,
            Provider = provider,
            CheckedAt = checkedAt
        };
    }

    public void Update(EmailVerificationStatus status, string? detail, string provider, DateTime checkedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        Status = status;
        Detail = detail;
        Provider = provider;
        CheckedAt = checkedAt;
    }
}
