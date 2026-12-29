using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

public interface IVerticalRepository
{
    Task<Vertical?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Vertical?> GetByKeyAsync(string key, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Vertical>> ListAsync(bool includeArchived = false, CancellationToken cancellationToken = default);

    Task AddAsync(Vertical vertical, CancellationToken cancellationToken = default);
}
