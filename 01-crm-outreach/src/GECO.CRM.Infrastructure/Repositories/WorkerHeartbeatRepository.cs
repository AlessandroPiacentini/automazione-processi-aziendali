using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class WorkerHeartbeatRepository(CrmDbContext dbContext) : IWorkerHeartbeatRepository
{
    public Task<WorkerHeartbeat?> GetByWorkerNameAsync(string workerName, CancellationToken cancellationToken = default) =>
        dbContext.WorkerHeartbeats.FirstOrDefaultAsync(h => h.WorkerName == workerName, cancellationToken);

    public async Task AddAsync(WorkerHeartbeat heartbeat, CancellationToken cancellationToken = default) =>
        await dbContext.WorkerHeartbeats.AddAsync(heartbeat, cancellationToken);

    public async Task<IReadOnlyList<WorkerHeartbeat>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await dbContext.WorkerHeartbeats.AsNoTracking().OrderBy(h => h.WorkerName).ToListAsync(cancellationToken);
}
