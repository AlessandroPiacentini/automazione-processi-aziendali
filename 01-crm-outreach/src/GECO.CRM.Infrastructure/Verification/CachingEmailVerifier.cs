using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Domain.Verification;
using Microsoft.Extensions.Options;

namespace GECO.CRM.Infrastructure.Verification;

/// <summary>
/// Decoratore esterno alla cascata (cache l'esito **finale**, non ogni singolo anello): cache
/// con TTL 90gg (non si ri-verifica lo stesso indirizzo due volte in un trimestre) + rate limit
/// giornaliero applicato solo sui cache-miss, perché un colpo di cache non costa nulla.
/// </summary>
public class CachingEmailVerifier(
    IEmailVerifier inner,
    IEmailVerificationCacheRepository cacheRepository,
    IOptions<EmailVerificationOptions> options,
    IUnitOfWork unitOfWork) : IEmailVerifier
{
    private const int CacheTtlDays = 90;

    public async Task<EmailVerificationResult> VerifyAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        var cutoff = DateTime.UtcNow.AddDays(-CacheTtlDays);

        var cached = await cacheRepository.GetAsync(normalized, cancellationToken);
        if (cached is not null && cached.CheckedAt >= cutoff)
        {
            return new EmailVerificationResult(cached.Status, cached.Detail, cached.Provider, cached.CheckedAt);
        }

        var todayUtc = DateTime.UtcNow.Date;
        var verifiedToday = await cacheRepository.CountCheckedSinceAsync(todayUtc, cancellationToken);
        if (verifiedToday >= options.Value.MaxVerificationsPerDay)
        {
            return new EmailVerificationResult(
                EmailVerificationStatus.RateLimited, $"Limite giornaliero di {options.Value.MaxVerificationsPerDay} verifiche raggiunto.", "cache", DateTime.UtcNow);
        }

        var result = await inner.VerifyAsync(normalized, cancellationToken);

        // RateLimited (dal provider esterno stesso, non dal nostro tetto sopra) non va in cache: il TTL
        // di 90gg lo bloccherebbe per un trimestre — punto 3, "nessun cambiamento, ritenta dopo".
        if (result.Status != EmailVerificationStatus.RateLimited)
        {
            if (cached is null)
            {
                await cacheRepository.AddAsync(EmailVerificationCache.Create(normalized, result.Status, result.Detail, result.Provider, result.CheckedAt), cancellationToken);
            }
            else
            {
                cached.Update(result.Status, result.Detail, result.Provider, result.CheckedAt);
            }
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return result;
    }
}
