using GECO.CRM.Domain.Repositories;

namespace GECO.CRM.Infrastructure.Health;

/// <summary>Salute calcolata di un worker, derivata dal suo ultimo battito registrato.</summary>
public sealed record WorkerHealthStatus(
    string WorkerName, string InstanceId, DateTime LastBeatAt, TimeSpan Age, bool IsHealthy,
    string Status, string? LastTickSummary, string Version);

public interface IWorkerHealthService
{
    Task<IReadOnlyList<WorkerHealthStatus>> GetHealthAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Un worker è sano se l'ultimo battito è entro 3× il proprio intervallo di tick — non un valore fisso: due worker con tick diversi
/// (300s vs 6h) hanno soglie di salute diverse per costruzione.
/// </summary>
public class WorkerHealthService(IWorkerHeartbeatRepository repository) : IWorkerHealthService
{
    public async Task<IReadOnlyList<WorkerHealthStatus>> GetHealthAsync(CancellationToken cancellationToken = default)
    {
        var heartbeats = await repository.GetAllAsync(cancellationToken);
        var now = DateTime.UtcNow;

        return heartbeats
            .Select(h =>
            {
                var age = now - h.LastBeatAt;
                var isHealthy = age <= TimeSpan.FromSeconds(h.TickIntervalSeconds * 3);
                return new WorkerHealthStatus(h.WorkerName, h.InstanceId, h.LastBeatAt, age, isHealthy, h.Status, h.LastTickSummary, h.Version);
            })
            .ToList();
    }
}
