namespace GECO.Omni.Judge.Core.Pipelines;

/// <summary>
/// Singolo step della pipeline di giudizio. Gli step sono singleton stateless registrati in DI
/// (§6.1); quelli opt-in vengono risolti internamente con <c>GetService&lt;T&gt;()</c> e sono
/// no-op quando la dipendenza non è registrata. Uno step imposta
/// <see cref="JudgmentPipelineContext.IsShortCircuited"/> per interrompere i restanti step.
/// </summary>
internal interface IJudgmentPipelineStep
{
    Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct);
}
