using GECO.Omni.Abstractions;
using System.Collections.Concurrent;

namespace GECO.Omni.Core;

/// <summary>
/// Implementazione in-memory di <see cref="IOrchestratorStateStore"/>.
/// Adatta per sviluppo e single-node. Per scenari multi-instance o survivability
/// al riavvio, registrare un'implementazione persistente (Redis, SQL) prima di
/// <c>AddGecoOmniCore</c>.
/// </summary>
internal sealed class InMemoryOrchestratorStateStore : IOrchestratorStateStore
{
    private readonly ConcurrentDictionary<string, AgentStateSnapshot> _store = new();

    public Task SaveOrchestratorStateAsync(
        string resumeToken, AgentStateSnapshot snapshot, CancellationToken ct = default)
    {
        _store[resumeToken] = snapshot;
        return Task.CompletedTask;
    }

    public Task<AgentStateSnapshot?> GetOrchestratorStateAsync(
        string resumeToken, CancellationToken ct = default)
    {
        _store.TryGetValue(resumeToken, out var snapshot);
        return Task.FromResult(snapshot);
    }
}
