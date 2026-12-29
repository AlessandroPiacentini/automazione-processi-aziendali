using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Tools.Hil;

/// <summary>
/// Background service that marks expired AgentQuestions every 5 minutes.
/// Expired questions will not be answered; their runs are eventually cancelled
/// by the Worker when it detects the question is no longer Pending.
/// </summary>
public sealed class AgentQuestionExpiryWorker : BackgroundService
{
    private readonly TimeProvider _time;

    private const int CheckIntervalMs = 5 * 60_000; // 5 minutes

    private readonly IAgentQuestionStore _store;
    private readonly ILogger<AgentQuestionExpiryWorker> _logger;

    public AgentQuestionExpiryWorker(
        IAgentQuestionStore store,
        ILogger<AgentQuestionExpiryWorker> logger, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _store  = store;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("AgentQuestionExpiryWorker started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(CheckIntervalMs, stoppingToken);

            try
            {
                var now     = _time.GetUtcNow();
                var expired = await _store.GetExpiredAsync(now, stoppingToken);

                foreach (var q in expired)
                {
                    await _store.SetExpiredAsync(q.TenantId, q.QuestionId, stoppingToken);
                    _logger.LogWarning("AgentQuestion expired: {QuestionId} trace={TraceId}", q.QuestionId, q.TraceId);
                }

                if (expired.Count > 0)
                    _logger.LogInformation("Expired {Count} agent questions.", expired.Count);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "AgentQuestionExpiryWorker check failed.");
            }
        }
    }
}
