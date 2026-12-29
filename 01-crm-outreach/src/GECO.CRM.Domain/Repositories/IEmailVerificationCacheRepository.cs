using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

public interface IEmailVerificationCacheRepository
{
    Task<EmailVerificationCache?> GetAsync(string email, CancellationToken cancellationToken = default);

    Task AddAsync(EmailVerificationCache entry, CancellationToken cancellationToken = default);

    /// <summary>Quante verifiche reali (cache miss, non colpi di cache) sono state fatte da <paramref name="sinceUtc"/>, per il rate limit giornaliero e per la visibilità in /impostazioni.</summary>
    Task<int> CountCheckedSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken = default);
}
