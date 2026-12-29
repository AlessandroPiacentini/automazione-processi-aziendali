using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Repositories;

public interface ISourceCandidateRepository
{
    Task<SourceCandidate?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<SourceCandidate?> GetByDedupKeyAsync(string dedupKey, CancellationToken cancellationToken = default);

    Task AddAsync(SourceCandidate candidate, CancellationToken cancellationToken = default);

    Task<SourceCandidateSearchResult> SearchAsync(SourceCandidateSearchQuery query, CancellationToken cancellationToken = default);
}

public sealed record SourceCandidateSearchQuery(Guid VerticalId, CandidateStatus? Status = null, int Page = 1, int PageSize = 50);

public sealed record SourceCandidateSearchResult(IReadOnlyList<SourceCandidate> Items, int TotalCount, int Page, int PageSize);
