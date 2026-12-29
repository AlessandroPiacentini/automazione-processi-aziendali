namespace GECO.Omni.Memory;

/// <summary>
/// Cross-document reasoning service. Detects contradictions, compares documents on a
/// shared topic, and builds grounding context for LLM prompts.
/// <para>
/// Register via <c>AddDocumentAnalysis()</c> in <c>Memory.Documents.Analysis</c>.
/// Requires <see cref="IDocumentMemoryService"/>, <see cref="IDocumentIndex"/>,
/// <see cref="IMemoryStore"/>, and <see cref="IContradictionClassifier"/> to already
/// be registered in the container.
/// </para>
/// </summary>
public interface IDocumentAnalysisService
{
    /// <summary>
    /// Scans every pair of chunks from the specified documents and returns those whose
    /// <see cref="IContradictionClassifier"/> score exceeds
    /// <see cref="CrossDocumentAnalysisRequest.ContradictionThreshold"/>.
    /// Results are sorted by contradiction score descending.
    /// </summary>
    Task<CrossDocumentContradictionReport> FindContradictionsAsync(
        CrossDocumentAnalysisRequest request, CancellationToken ct = default);

    /// <summary>
    /// Retrieves the top-K chunks most relevant to <see cref="CrossDocumentCompareRequest.FocusQuery"/>
    /// from each requested document and assembles them into a side-by-side
    /// <see cref="ComparativeSummary"/> without requiring an LLM call.
    /// </summary>
    Task<ComparativeSummary> CompareAsync(
        CrossDocumentCompareRequest request, CancellationToken ct = default);

    /// <summary>
    /// Aggregates and deduplicates the top-K chunks for <paramref name="query"/> from each
    /// document in <paramref name="documentIds"/>, returning a
    /// <see cref="CrossDocumentContext"/> suitable for injecting into an LLM prompt.
    /// Near-identical chunks (same normalised text) are deduplicated.
    /// </summary>
    /// <param name="query">Free-text query used to retrieve relevant chunks.</param>
    /// <param name="documentIds">Documents to include in the context.</param>
    /// <param name="tenantId">Tenant that owns the documents.</param>
    /// <param name="topKPerDocument">Maximum chunks to retrieve per document. Default is 3.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<CrossDocumentContext> BuildContextAsync(
        string query,
        IReadOnlyList<string> documentIds,
        string tenantId,
        int topKPerDocument = 3,
        CancellationToken ct = default);
}
