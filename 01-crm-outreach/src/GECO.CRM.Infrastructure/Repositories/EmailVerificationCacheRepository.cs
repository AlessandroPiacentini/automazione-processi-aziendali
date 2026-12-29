using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class EmailVerificationCacheRepository(CrmDbContext dbContext) : IEmailVerificationCacheRepository
{
    public Task<EmailVerificationCache?> GetAsync(string email, CancellationToken cancellationToken = default) =>
        dbContext.EmailVerificationCaches.FirstOrDefaultAsync(e => e.Email == email.Trim().ToLowerInvariant(), cancellationToken);

    public async Task AddAsync(EmailVerificationCache entry, CancellationToken cancellationToken = default) =>
        await dbContext.EmailVerificationCaches.AddAsync(entry, cancellationToken);

    public Task<int> CountCheckedSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken = default) =>
        dbContext.EmailVerificationCaches.CountAsync(e => e.CheckedAt >= sinceUtc, cancellationToken);
}
