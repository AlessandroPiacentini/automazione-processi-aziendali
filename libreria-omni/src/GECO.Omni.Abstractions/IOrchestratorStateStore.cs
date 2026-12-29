namespace GECO.Omni.Abstractions;

/// <summary>
/// Store dedicato alla persistenza dello stato dell'orchestratore tra sospensioni e riprese.
/// A differenza di <see cref="IConversationStateStore"/> (cronologia messaggi),
/// gestisce snapshot dell'intera macchina a stati del ciclo agentico.
/// <para>
/// L'implementazione di default è in-memory (<c>InMemoryOrchestratorStateStore</c>).
/// Gli host possono registrare un'implementazione persistente (es. Redis, SQL) prima di
/// <c>AddGecoOmniCore</c> per supportare la reidratazione tra riavvii del server.
/// </para>
/// </summary>
public interface IOrchestratorStateStore
{
    Task SaveOrchestratorStateAsync(string resumeToken, AgentStateSnapshot snapshot, CancellationToken ct = default);

    Task<AgentStateSnapshot?> GetOrchestratorStateAsync(string resumeToken, CancellationToken ct = default);
}
