using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Guardrails;
using GECO.CRM.Infrastructure.Health;
using GECO.CRM.Infrastructure.Sequences;
using GECO.CRM.Worker.Mailing;
using Microsoft.Extensions.Options;

namespace GECO.CRM.Worker.Sequences;

/// <summary>Tick ogni 30 minuti, fisso (nessuna nuova sezione di configurazione: riusa <see cref="OutboundWorkerOptions"/>, le stesse soglie guard-rail del Worker di invio).</summary>
public class SequenceEngineWorker(
    IServiceScopeFactory scopeFactory, IOptions<OutboundWorkerOptions> options, ILogger<SequenceEngineWorker> logger) : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(30);
    private readonly OutboundWorkerOptions _options = options.Value;
    private readonly string _instanceId = Guid.NewGuid().ToString("N");
    private static readonly string Version = typeof(SequenceEngineWorker).Assembly.GetName().Version?.ToString() ?? "dev";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var status = "Ok";
            var summary = "Ciclo completato senza errori.";
            try
            {
                var result = await RunOnceAsync(stoppingToken);
                summary = $"{result.Advanced} avanzate, {result.Stopped} interrotte, {result.Completed} completate, {result.Rescheduled} riprogrammate, {result.Skipped} saltate (kill switch/contatto mancante).";
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Errore nel motore di sequenza.");
                status = "Error";
                summary = ex.Message;
            }

            await RecordHeartbeatAsync(status, summary, stoppingToken);
            await Task.Delay(TickInterval, stoppingToken);
        }
    }

    /// <summary>Pubblico apposta: chiamabile direttamente dai test senza passare da ExecuteAsync.</summary>
    public async Task<SequenceEngineResult> RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var engine = scope.ServiceProvider.GetRequiredService<SequenceEngineService>();
        var sendJobQueue = scope.ServiceProvider.GetRequiredService<ISendJobQueue>();
        var guardrailEvaluator = scope.ServiceProvider.GetRequiredService<GuardrailEvaluator>();

        var utcNow = DateTime.UtcNow;
        var sentToday = await sendJobQueue.CountSentSinceAsync(utcNow.Date, cancellationToken);
        var sentProbableToday = await guardrailEvaluator.CountProbableEmailsSentTodayAsync(utcNow, cancellationToken);
        var thresholds = new GuardrailThresholds(
            _options.DailyCap, sentToday, _options.PerDomainWeeklyCap, _options.PerCompanyActiveContactsCap,
            _options.QuietHoursStart, _options.QuietHoursEnd, _options.SendOnWeekends, _options.TimeZoneId,
            _options.PerContactWindowDays, _options.MaxTouchesPerContact,
            _options.ProbableEmailDailyCap, sentProbableToday);

        return await engine.RunAsync(utcNow, thresholds, cancellationToken);
    }

    private async Task RecordHeartbeatAsync(string status, string summary, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var heartbeatService = scope.ServiceProvider.GetRequiredService<HeartbeatService>();
            await heartbeatService.RecordBeatAsync(
                nameof(SequenceEngineWorker), _instanceId, status, summary, (int)TickInterval.TotalSeconds, Version, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Errore nella registrazione del battito.");
        }
    }
}
