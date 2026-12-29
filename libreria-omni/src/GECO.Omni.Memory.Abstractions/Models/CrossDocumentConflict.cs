namespace GECO.Omni.Memory;

/// <summary>
/// A contradiction detected between two chunks from different documents.
/// </summary>
/// <param name="ChunkA">First conflicting chunk (from document A).</param>
/// <param name="ChunkB">Second conflicting chunk (from document B).</param>
/// <param name="ContradictionScore">
/// Score in [0, 1] produced by <see cref="IContradictionClassifier"/>.
/// Higher means stronger contradiction.
/// </param>
/// <param name="Explanation">
/// Human-readable explanation of the conflict, if available.
/// <see langword="null"/> when no LLM explainer is registered.
/// </param>
public sealed record CrossDocumentConflict(
    DocumentChunkResult ChunkA,
    DocumentChunkResult ChunkB,
    float ContradictionScore,
    string? Explanation = null);
