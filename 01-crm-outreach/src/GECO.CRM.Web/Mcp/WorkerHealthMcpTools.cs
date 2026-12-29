using System.ComponentModel;
using GECO.CRM.Infrastructure.Health;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

/// <summary>Salute del Worker via MCP — sola lettura, nessun'azione.</summary>
[McpServerToolType]
public static class WorkerHealthMcpTools
{
    [McpServerTool(Name = "outreach_worker_health"), Description(
        "Stato di salute di ogni worker (OutboundMailWorker, InboundMailWorker, PredictionResolverWorker): ultimo battito, età, sano/non sano.")]
    public static async Task<IReadOnlyList<McpWorkerHealthDto>> GetWorkerHealth(
        IWorkerHealthService workerHealthService,
        CancellationToken cancellationToken = default)
    {
        var health = await workerHealthService.GetHealthAsync(cancellationToken);
        return health.Select(ToDto).ToList();
    }

    private static McpWorkerHealthDto ToDto(WorkerHealthStatus s) => new(
        s.WorkerName, s.InstanceId, s.LastBeatAt, (long)s.Age.TotalSeconds, s.IsHealthy, s.Status, s.LastTickSummary, s.Version);
}
