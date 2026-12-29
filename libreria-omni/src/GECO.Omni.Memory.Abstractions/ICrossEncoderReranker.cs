namespace GECO.Omni.Memory;

/// <summary>
/// Port for a cross-encoder reranker. A cross-encoder evaluates each (query, candidate) pair
/// jointly in a single forward pass, producing a relevance score that captures fine-grained
/// interactions impossible with bi-encoder vectors.
/// </summary>
/// <remarks>
/// Implementations: <c>OnnxCrossEncoderReranker</c> (in-process ONNX),
/// <c>CohereRerankerProvider</c> (HTTP API).
/// When no implementation is registered, the composite rerank step falls back to
/// the V1 composite formula (similarity + importance + recency + scope).
/// </remarks>
public interface ICrossEncoderReranker
{
    /// <summary>
    /// Scores each candidate against <paramref name="query"/> and returns results in the same
    /// order as <paramref name="candidates"/>. Scores are in [0, 1].
    /// </summary>
    Task<IReadOnlyList<RerankingResult>> RerankAsync(
        string query,
        IReadOnlyList<RerankingCandidate> candidates,
        CancellationToken ct = default);
}

/// <summary>A candidate document to be scored against a query.</summary>
/// <param name="Id">Opaque identifier — returned unchanged in <see cref="RerankingResult"/>.</param>
/// <param name="Text">The document text to compare against the query.</param>
public sealed record RerankingCandidate(string Id, string Text);

/// <summary>Cross-encoder relevance score for a single candidate.</summary>
/// <param name="Id">The <see cref="RerankingCandidate.Id"/> this result corresponds to.</param>
/// <param name="Score">Relevance score in [0, 1]. Higher is more relevant.</param>
public sealed record RerankingResult(string Id, float Score);
