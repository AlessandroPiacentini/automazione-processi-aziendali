using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class SourceCandidateRepository(CrmDbContext dbContext) : ISourceCandidateRepository
{
    public Task<SourceCandidate?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.SourceCandidates.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<SourceCandidate?> GetByDedupKeyAsync(string dedupKey, CancellationToken cancellationToken = default) =>
        dbContext.SourceCandidates.FirstOrDefaultAsync(c => c.DedupKey == dedupKey, cancellationToken);

    public async Task AddAsync(SourceCandidate candidate, CancellationToken cancellationToken = default) =>
        await dbContext.SourceCandidates.AddAsync(candidate, cancellationToken);

    public async Task<SourceCandidateSearchResult> SearchAsync(SourceCandidateSearchQuery query, CancellationToken cancellationToken = default)
    {
        var filtered = dbContext.SourceCandidates.AsNoTracking().Where(c => c.VerticalId == query.VerticalId);
        if (query.Status is not null)
        {
            filtered = filtered.Where(c => c.Status == query.Status);
        }

        var totalCount = await filtered.CountAsync(cancellationToken);

        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);
        var items = await filtered
            .OrderByDescending(c => c.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new SourceCandidateSearchResult(items, totalCount, page, pageSize);
    }
}
