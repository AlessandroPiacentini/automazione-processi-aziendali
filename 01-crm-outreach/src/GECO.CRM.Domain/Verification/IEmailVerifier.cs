namespace GECO.CRM.Domain.Verification;

public enum EmailVerificationStatus
{
    Valid,
    Invalid,
    CatchAll,
    Unknown,
    RateLimited
}

public sealed record EmailVerificationResult(EmailVerificationStatus Status, string? Detail, string Provider, DateTime CheckedAt);

/// <summary>"confermare che la casella esiste, senza inviare nulla". Implementazioni componibili in cascata in Infrastructure/Verification.</summary>
public interface IEmailVerifier
{
    Task<EmailVerificationResult> VerifyAsync(string email, CancellationToken cancellationToken = default);
}
