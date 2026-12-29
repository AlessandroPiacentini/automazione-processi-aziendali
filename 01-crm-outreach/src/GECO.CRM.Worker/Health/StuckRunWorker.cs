using GECO.CRM.Infrastructure.Health;

namespace GECO.CRM.Worker.Health;

/// <summary>Tick orario, intervallo fisso (stesso ragionamento di PredictionResolverWorker: un solo valore non giustifica una sezione di configurazione).</summary>
public class StuckRunWorker(IServiceScopeFactory scopeFactory, ILogger<StuckRunWorker> logger) : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<StuckRunReconciliationService>();
                var count = await service.RunAsync(stoppingToken);
                if (count > 0)
                {
                    logger.LogWarning("{Count} AgentRun marcati Interrotto (InCorso da più di 2 ore).", count);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Errore nella riconciliazione dei run bloccati.");
            }

            await Task.Delay(TickInterval, stoppingToken);
        }
    }
}
