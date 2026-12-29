using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;

namespace GECO.CRM.Infrastructure.Health;

/// <summary>
/// Registra il battito di un worker — chiamato a ogni tick da OutboundMailWorker,
/// InboundMailWorker, PredictionResolverWorker. Upsert su <see cref="WorkerHeartbeat.WorkerName"/>:
/// una riga per worker, mai uno storico.
/// </summary>
public class HeartbeatService(IWorkerHeartbeatRepository repository, IUnitOfWork unitOfWork)
{
    public async Task RecordBeatAsync(
        string workerName, string instanceId, string status, string? lastTickSummary,
        int tickIntervalSeconds, string version, CancellationToken cancellationToken = default)
    {
        var heartbeat = await repository.GetByWorkerNameAsync(workerName, cancellationToken);
        if (heartbeat is null)
        {
            heartbeat = WorkerHeartbeat.Create(workerName, instanceId, status, lastTickSummary, tickIntervalSeconds, version);
            await repository.AddAsync(heartbeat, cancellationToken);
        }
        else
        {
            heartbeat.RecordBeat(instanceId, status, lastTickSummary, tickIntervalSeconds, version);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
