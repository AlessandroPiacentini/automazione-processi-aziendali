namespace GECO.Omni.Memory;

/// <summary>
/// Metadata describing the embedding vector attached to a <see cref="MemoryItem"/>.
/// </summary>
/// <param name="ProviderId">Identifies the provider and model, e.g. <c>"ollama:nomic-embed-text"</c>.</param>
/// <param name="ModelVersion">Version of the embedding model, e.g. <c>"v1.5"</c>.</param>
/// <param name="Dimensions">Number of dimensions in the embedding vector.</param>
/// <param name="ComputedAt">UTC timestamp when the embedding was computed.</param>
public sealed record EmbeddingMetadata(
    string ProviderId,
    string ModelVersion,
    int Dimensions,
    DateTime ComputedAt);
