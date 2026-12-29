namespace GECO.Omni.Judge.Core.Pipelines.Steps;

/// <summary>
/// Step 1: valida la richiesta prima di qualunque I/O. TenantId deve rispettare l'allowlist
/// (<see cref="TenantIdValidator"/>); RubricId deve essere presente (la sua risolvibilità
/// effettiva è verificata da <see cref="RubricResolutionStep"/>).
/// </summary>
internal sealed class ValidationStep : IJudgmentPipelineStep
{
    public Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct)
    {
        var request = context.Request;

        if (!TenantIdValidator.IsValid(request.TenantId))
        {
            throw new JudgeOperationException(
                $"TenantId '{request.TenantId}' non valido: deve rispettare l'espressione ^[a-zA-Z0-9_-]+$.");
        }

        if (string.IsNullOrWhiteSpace(request.RubricId))
            throw new JudgeOperationException("RubricId non può essere vuoto.");

        return Task.CompletedTask;
    }
}
