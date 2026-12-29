namespace GECO.Omni.Memory;

/// <summary>
/// Extension of <see cref="IEmbeddingProvider"/> that additionally produces a sparse lexical
/// vector alongside the standard dense vector. Implementations: <c>BgeM3EmbeddingProvider</c>.
/// </summary>
/// <remarks>
/// Consumers should check for this interface via <c>provider is ISparseEmbeddingProvider</c>
/// at registration time. When absent, the recall pipeline operates in dense-only mode (V1 compat).
/// </remarks>
public interface ISparseEmbeddingProvider : IEmbeddingProvider
{
    /// <summary>
    /// Produces a sparse lexical weight vector (SPLADE-style) for the given content.
    /// Keys are vocabulary token ids; values are non-negative relevance weights.
    /// </summary>
    /// <exception cref="MemoryEmbeddingException">Thrown on provider error.</exception>
    Task<SparseVector> EmbedSparseAsync(MemoryContent content, CancellationToken ct = default);

    /// <summary>
    /// Batch variant of <see cref="EmbedSparseAsync"/>. Providers without native batch support
    /// should implement via parallel individual calls.
    /// </summary>
    Task<IReadOnlyList<SparseVector>> EmbedSparseBatchAsync(
        IReadOnlyList<MemoryContent> contents, CancellationToken ct = default);
}

/// <summary>
/// Sparse lexical weight vector: a mapping from vocabulary token-id to relevance weight.
/// Only non-zero entries are stored, making the representation memory-efficient.
/// </summary>
public sealed class SparseVector
{
    /// <summary>Non-zero weights keyed by vocabulary token id.</summary>
    public IReadOnlyDictionary<int, float> Weights { get; }

    /// <summary>Initialises a sparse vector from a pre-computed weight dictionary.</summary>
    public SparseVector(IReadOnlyDictionary<int, float> weights) => Weights = weights;

    /// <summary>
    /// Inner product between two sparse vectors.
    /// Used as the lexical relevance score in hybrid search (RRF or weighted sum).
    /// </summary>
    public float DotProduct(SparseVector other)
    {
        // Iterate over the smaller vector for efficiency.
        var (small, large) = Weights.Count <= other.Weights.Count
            ? (Weights, other.Weights)
            : (other.Weights, Weights);

        var sum = 0f;
        foreach (var (tokenId, weight) in small)
        {
            if (large.TryGetValue(tokenId, out var w))
                sum += weight * w;
        }
        return sum;
    }
}
