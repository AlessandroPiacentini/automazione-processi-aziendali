using GECO.Omni.Judge;
using GECO.Omni.Judge.Core.Judges;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Judge.Core.Pipelines.Steps;

/// <summary>
/// Step 7: backstop di validazione strutturale a livello di pipeline, indipendente da quale
/// <see cref="IJudge"/> abbia prodotto il verdetto. A differenza del retry interno di
/// <c>LlmJudge</c> (che può reinterrogare l'LLM con un prompt corretto), questo step non ha
/// accesso al judge: se il verdetto è ancora strutturalmente invalido a questo punto, lo
/// declassa direttamente a <see cref="VerdictOutcome.Inconclusive"/>.
/// </summary>
internal sealed class VerdictValidationStep(ILogger<VerdictValidationStep> logger) : IJudgmentPipelineStep
{
    public Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct)
    {
        if (context.Verdict is null || context.Rubric is null)
            return Task.CompletedTask;

        var error = VerdictStructuralValidator.Validate(context.Verdict, context.Rubric, context.Evidence);
        if (error is null)
            return Task.CompletedTask;

        logger.LogWarning(
            "Verdetto strutturalmente invalido per il tenant '{Tenant}' (rubrica '{Rubric}'): {Error}. Declassato a Inconclusive.",
            context.Request.TenantId, context.Rubric.RubricId, error);

        context.Verdict = context.Verdict with
        {
            Outcome = VerdictOutcome.Inconclusive,
            Summary = $"Verdetto declassato a Inconclusive per violazione strutturale: {error}",
        };

        return Task.CompletedTask;
    }
}
