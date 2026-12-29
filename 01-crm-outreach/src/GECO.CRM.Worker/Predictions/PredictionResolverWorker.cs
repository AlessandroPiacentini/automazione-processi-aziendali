using GECO.CRM.Infrastructure.Health;
using GECO.CRM.Infrastructure.Predictions;

namespace GECO.CRM.Worker.Predictions;

/// <summary>Risolve le predizioni scadute ogni 6 ore — intervallo fisso, nessuna opzione configurabile: un solo valore non giustifica una sezione di configurazione dedicata.</summary>
public class PredictionResolverWorker(IServiceScopeFactory scopeFactory, ILogger<PredictionResolverWorker> logger) : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromHours(6);
    private readonly string _instanceId = Guid.NewGuid().ToString("N");
    private static readonly string Version = typeof(PredictionResolverWorker).Assembly.GetName().Version?.ToString() ?? "dev";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var status = "Ok";
            var summary = "Ciclo completato senza errori.";
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var resolver = scope.ServiceProvider.GetRequiredService<PredictionResolverService>();
                await resolver.RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Errore nella risoluzione delle predizioni.");
                status = "Error";
                summary = ex.Message;
            }

            await RecordHeartbeatAsync(status, summary, stoppingToken);
            await Task.Delay(TickInterval, stoppingToken);
        }
    }

    private async Task RecordHeartbeatAsync(string status, string summary, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var heartbeatService = scope.ServiceProvider.GetRequiredService<HeartbeatService>();
            await heartbeatService.RecordBeatAsync(
                nameof(PredictionResolverWorker), _instanceId, status, summary, (int)TickInterval.TotalSeconds, Version, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Errore nella registrazione del battito.");
        }
    }
}
