using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

public interface IDomainEmailPatternRepository
{
    Task<DomainEmailPattern?> GetByDomainAsync(string domain, CancellationToken cancellationToken = default);

    Task AddAsync(DomainEmailPattern pattern, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DomainEmailPattern>> GetAllAsync(CancellationToken cancellationToken = default);
}
