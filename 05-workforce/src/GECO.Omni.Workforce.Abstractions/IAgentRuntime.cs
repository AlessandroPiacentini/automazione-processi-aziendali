namespace GECO.Omni.Workforce;

/// <summary>
/// Il motore che esegue un agente (NFR-015): oggi Claude Code (<c>GECO.Omni.Workforce.Runtime.ClaudeCode</c>), domani
/// un altro, senza toccare il control plane. Una chiamata è un turno di lavoro dell'agente su un task, in una sessione
/// che il chiamante sceglie e può riprendere (modo <c>task</c>, ADR-003).
/// </summary>
public interface IAgentRuntime
{
    /// <summary>
    /// Esegue un turno e ne restituisce gli eventi nell'ordine in cui accadono. L'ultimo evento è sempre
    /// <see cref="AgentRunCompleted"/>, anche quando il turno fallisce, scade o viene annullato.
    /// </summary>
    IAsyncEnumerable<AgentRunEvent> RunAsync(AgentRunRequest request, CancellationToken ct = default);
}
