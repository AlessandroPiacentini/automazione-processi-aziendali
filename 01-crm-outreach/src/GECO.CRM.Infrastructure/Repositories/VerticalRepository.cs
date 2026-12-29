using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class VerticalRepository(CrmDbContext dbContext) : IVerticalRepository
{
    public Task<Vertical?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Verticals.FirstOrDefaultAsync(v => v.Id == id, cancellationToken);

    public Task<Vertical?> GetByKeyAsync(string key, CancellationToken cancellationToken = default) =>
        dbContext.Verticals.FirstOrDefaultAsync(v => v.Key == key, cancellationToken);

    public async Task<IReadOnlyList<Vertical>> ListAsync(bool includeArchived = false, CancellationToken cancellationToken = default)
    {
        var query = dbContext.Verticals.AsQueryable();
        if (!includeArchived)
        {
            query = query.Where(v => v.Status != VerticalStatus.Archiviato);
        }
        return await query.OrderBy(v => v.Name).ToListAsync(cancellationToken);
    }

    public async Task AddAsync(Vertical vertical, CancellationToken cancellationToken = default) =>
        await dbContext.Verticals.AddAsync(vertical, cancellationToken);
}
