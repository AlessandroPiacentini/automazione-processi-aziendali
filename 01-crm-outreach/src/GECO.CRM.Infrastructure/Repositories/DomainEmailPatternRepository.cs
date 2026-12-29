using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class DomainEmailPatternRepository(CrmDbContext dbContext) : IDomainEmailPatternRepository
{
    public Task<DomainEmailPattern?> GetByDomainAsync(string domain, CancellationToken cancellationToken = default) =>
        dbContext.DomainEmailPatterns.FirstOrDefaultAsync(p => p.Domain == domain.ToLowerInvariant(), cancellationToken);

    public async Task AddAsync(DomainEmailPattern pattern, CancellationToken cancellationToken = default) =>
        await dbContext.DomainEmailPatterns.AddAsync(pattern, cancellationToken);

    public async Task<IReadOnlyList<DomainEmailPattern>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await dbContext.DomainEmailPatterns.AsNoTracking().OrderBy(p => p.Domain).ToListAsync(cancellationToken);
}
