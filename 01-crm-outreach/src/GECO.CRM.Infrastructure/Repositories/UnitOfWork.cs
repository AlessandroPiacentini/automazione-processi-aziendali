using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;

namespace GECO.CRM.Infrastructure.Repositories;

public class UnitOfWork(CrmDbContext dbContext) : IUnitOfWork
{
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}
