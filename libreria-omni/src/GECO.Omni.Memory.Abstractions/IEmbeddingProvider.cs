namespace GECO.Omni.Memory;

/// <summary>
/// Port for a specific embedding model. Implementations: <c>OllamaEmbeddingProvider</c>, <c>OpenAiEmbeddingProvider</c>.
/// A provider handles exactly one <see cref="SupportedContentType"/> in V1.
/// </summary>
public interface IEmbeddingProvider
{
    /// <summary>
    /// Unique identifier combining provider and model name, e.g. <c>"ollama:nomic-embed-text"</c>.
    /// Used in <see cref="EmbeddingMetadata.ProviderId"/>.
    /// </summary>
    string ProviderId { get; }

    /// <summary>Model version string, e.g. <c>"v1.5"</c>.</summary>
    string ModelVersion { get; }

    /// <summary>Number of dimensions produced by this provider.</summary>
    int Dimensions { get; }

    /// <summary>
    /// The <see cref="MemoryContent"/> derived type this provider can embed.
    /// For V1 text-only providers: <c>typeof(TextMemoryContent)</c>.
    /// </summary>
    Type SupportedContentType { get; }

    /// <summary>
    /// Embeds a single content item and returns the float vector.
    /// </summary>
    /// <exception cref="MemoryEmbeddingException">Thrown on provider error, timeout, or unsupported content type.</exception>
    Task<float[]> EmbedAsync(MemoryContent content, CancellationToken ct = default);

    /// <summary>
    /// Embeds a batch of content items. Providers that lack native batch support
    /// should implement this via parallel individual calls.
    /// </summary>
    /// <exception cref="MemoryEmbeddingException">Thrown on provider error.</exception>
    Task<IReadOnlyList<float[]>> EmbedBatchAsync(IReadOnlyList<MemoryContent> contents, CancellationToken ct = default);
}
