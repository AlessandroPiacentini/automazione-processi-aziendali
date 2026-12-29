using GECO.Omni.Abstractions;
using System.Collections.Concurrent;

namespace GECO.Omni.Core;

/// <summary>
/// Implementazione in-memory di <see cref="IConversationStateStore"/>. Thread-safe.
/// Lo stato vive per il lifetime del container DI (singleton) e viene perso al restart.
/// Per scenari multi-istanza o resume-after-restart registrare un'implementazione
/// persistente (es. RedisConversationStateStore) prima di <c>AddGecoOmniCore</c>.
/// </summary>
internal sealed class InMemoryConversationStateStore : IConversationStateStore
{
    private readonly ConcurrentDictionary<string, IReadOnlyList<AiMessage>> _store = new();

    public Task SaveAsync(string conversationId, IReadOnlyList<AiMessage> history, CancellationToken ct = default)
    {
        _store[conversationId] = history;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<AiMessage>?> GetAsync(string conversationId, CancellationToken ct = default)
    {
        _store.TryGetValue(conversationId, out var history);
        return Task.FromResult<IReadOnlyList<AiMessage>?>(history);
    }

    public Task DeleteAsync(string conversationId, CancellationToken ct = default)
    {
        _store.TryRemove(conversationId, out _);
        return Task.CompletedTask;
    }
}
