using GECO.CRM.Infrastructure.EmailPatterns;
using GECO.CRM.Infrastructure.Health;

namespace GECO.CRM.Worker.EmailPatterns;

/// <summary>
/// Ricalcolo settimanale, intervallo fisso (stesso ragionamento di
/// PredictionResolverWorker: un solo valore non giustifica una sezione di configurazione).
/// **Deviazione dichiarata**: il ricalcolo "a ogni nuova email confermata" (l'altra metà del punto 4)
/// non è cablato — richiederebbe un meccanismo di eventi/hook che non esiste in nessun'altra parte di
/// questo repo (nessun event bus, nessun dominio-event); il ricalcolo settimanale resta l'unico
/// percorso oggi, dichiarato invece di introdurre un'infrastruttura di eventi solo per questo.
/// </summary>
public class DomainEmailPatternWorker(IServiceScopeFactory scopeFactory, ILogger<DomainEmailPatternWorker> logger) : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromDays(7);
    private readonly string _instanceId = Guid.NewGuid().ToString("N");
    private static readonly string Version = typeof(DomainEmailPatternWorker).Assembly.GetName().Version?.ToString() ?? "dev";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var status = "Ok";
            var summary = "Ciclo completato senza errori.";
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var learner = scope.ServiceProvider.GetRequiredService<EmailPatternLearner>();
                var domainsUpdated = await learner.RunAsync(stoppingToken);
                summary = $"{domainsUpdated} domini ricalcolati.";
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Errore nel ricalcolo dei pattern email.");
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
                nameof(DomainEmailPatternWorker), _instanceId, status, summary, (int)TickInterval.TotalSeconds, Version, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Errore nella registrazione del battito.");
        }
    }
}
