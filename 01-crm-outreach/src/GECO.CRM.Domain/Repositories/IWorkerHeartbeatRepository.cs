using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

public interface IWorkerHeartbeatRepository
{
    Task<WorkerHeartbeat?> GetByWorkerNameAsync(string workerName, CancellationToken cancellationToken = default);

    Task AddAsync(WorkerHeartbeat heartbeat, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WorkerHeartbeat>> GetAllAsync(CancellationToken cancellationToken = default);
}
