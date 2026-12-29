namespace GECO.Omni.Memory;

/// <summary>
/// Routes embedding requests to the registered <see cref="IEmbeddingProvider"/>
/// that handles the given <see cref="MemoryContent"/> type.
/// In V1 there is only one provider (text); the router API is designed for
/// future multi-modal support without breaking changes.
/// </summary>
public interface IEmbeddingRouter
{
    /// <summary>
    /// Embeds the given content by delegating to the appropriate registered provider.
    /// </summary>
    /// <exception cref="MemoryEmbeddingException">
    /// Thrown when no provider is registered for the content type, or the provider fails.
    /// </exception>
    Task<float[]> EmbedAsync(MemoryContent content, CancellationToken ct = default);

    /// <summary>
    /// Returns the registered provider for the given content type.
    /// </summary>
    /// <exception cref="MemoryEmbeddingException">Thrown when no provider is registered for <paramref name="contentType"/>.</exception>
    IEmbeddingProvider GetProviderFor(Type contentType);

    /// <summary>
    /// Returns <see langword="true"/> when a provider is registered for the given content type.
    /// </summary>
    bool CanEmbed(Type contentType);
}
