using GECO.Omni.Judge.Core.Diagnostics;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Judge.Core.Pipelines;

/// <summary>
/// Orchestra la sequenza di <see cref="IJudgmentPipelineStep"/> registrati in DI (§6.1):
/// Validate → ResolveRubric → CollectEvidence → NormalizeEvidence → BudgetEvidence → Judge
/// → ValidateVerdict → Calibrate → [Diagnose] → ApplyPolicies → Store → Audit → Telemetry.
/// L'ordine di esecuzione è l'ordine di registrazione in <c>AddOmniJudgeCore</c>.
/// </summary>
internal sealed class JudgmentPipeline(
    IEnumerable<IJudgmentPipelineStep> steps,
    ILogger<JudgmentPipeline> logger)
{
    /// <summary>
    /// Esegue tutti gli step in sequenza sul context, fermandosi non appena uno step imposta
    /// <see cref="JudgmentPipelineContext.IsShortCircuited"/>. Le eccezioni sollevate da uno step
    /// vengono tradotte in <see cref="JudgeOperationException"/> (a meno che non lo siano già).
    /// </summary>
    public async Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct)
    {
        foreach (var step in steps)
        {
            ct.ThrowIfCancellationRequested();

            using var stepActivity = JudgeCoreActivitySource.Instance.StartActivity($"judge.step.{step.GetType().Name}");

            try
            {
                await step.ExecuteAsync(context, ct);
            }
            catch (JudgeOperationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new JudgeOperationException(
                    $"Lo step '{step.GetType().Name}' della pipeline di giudizio ha fallito: {ex.Message}", ex);
            }

            if (context.IsShortCircuited)
            {
                logger.LogDebug(
                    "Pipeline di giudizio interrotta dopo lo step '{Step}' per il tenant '{Tenant}'.",
                    step.GetType().Name, context.Request.TenantId);
                break;
            }
        }
    }
}
