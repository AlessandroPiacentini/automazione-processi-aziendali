using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class ForbiddenPhraseRepository(CrmDbContext dbContext) : IForbiddenPhraseRepository
{
    public async Task AddAsync(ForbiddenPhrase phrase, CancellationToken cancellationToken = default) =>
        await dbContext.ForbiddenPhrases.AddAsync(phrase, cancellationToken);

    public Task<ForbiddenPhrase?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.ForbiddenPhrases.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<IReadOnlyList<ForbiddenPhrase>> ListAsync(Guid? verticalId = null, CancellationToken cancellationToken = default)
    {
        var query = verticalId is null
            ? dbContext.ForbiddenPhrases.AsNoTracking().Where(p => p.VerticalId == null)
            : dbContext.ForbiddenPhrases.AsNoTracking().Where(p => p.VerticalId == null || p.VerticalId == verticalId);

        return await query.OrderByDescending(p => p.AddedAt).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ForbiddenPhrase>> GetActiveAsync(Guid? verticalId, CancellationToken cancellationToken = default)
    {
        var query = dbContext.ForbiddenPhrases.AsNoTracking().Where(p => p.IsActive);
        query = verticalId is null
            ? query.Where(p => p.VerticalId == null)
            : query.Where(p => p.VerticalId == null || p.VerticalId == verticalId);

        return await query.ToListAsync(cancellationToken);
    }
}
