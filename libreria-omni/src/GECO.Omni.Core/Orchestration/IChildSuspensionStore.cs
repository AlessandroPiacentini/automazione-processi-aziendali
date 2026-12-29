using System.Collections.Concurrent;

namespace GECO.Omni.Core;

/// <summary>
/// Memorizza la relazione tra una tool call di delegazione sospesa (parent) e il token di resume
/// del sub-agente figlio. Consente a DelegateToAgentTool di riprendere il figlio quando
/// il parent orchestratore viene a sua volta ripreso dall'utente.
/// </summary>
public interface IChildSuspensionStore
{
    Task StoreAsync(string parentCallId, string childAgent, string childResumeToken);
    Task<ChildSuspensionEntry?> GetAsync(string parentCallId);
    Task RemoveAsync(string parentCallId);
}

public record ChildSuspensionEntry(string ChildAgent, string ChildResumeToken);

internal sealed class InMemoryChildSuspensionStore : IChildSuspensionStore
{
    private readonly ConcurrentDictionary<string, ChildSuspensionEntry> _store = new();

    public Task StoreAsync(string parentCallId, string childAgent, string childResumeToken)
    {
        _store[parentCallId] = new ChildSuspensionEntry(childAgent, childResumeToken);
        return Task.CompletedTask;
    }

    public Task<ChildSuspensionEntry?> GetAsync(string parentCallId)
    {
        _store.TryGetValue(parentCallId, out var entry);
        return Task.FromResult(entry);
    }

    public Task RemoveAsync(string parentCallId)
    {
        _store.TryRemove(parentCallId, out _);
        return Task.CompletedTask;
    }
}
