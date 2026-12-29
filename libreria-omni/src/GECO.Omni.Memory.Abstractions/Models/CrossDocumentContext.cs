namespace GECO.Omni.Memory;

/// <summary>
/// A structured, de-duplicated aggregation of chunks from multiple documents,
/// ready to be injected into an LLM prompt as grounding context.
/// Produced by <see cref="IDocumentAnalysisService.BuildContextAsync"/>.
/// </summary>
/// <param name="Query">The query used to retrieve the chunks.</param>
/// <param name="Chunks">
/// Deduplicated chunks from all requested documents, sorted by score descending.
/// </param>
/// <param name="Elapsed">Wall-clock time spent building the context.</param>
public sealed record CrossDocumentContext(
    string Query,
    IReadOnlyList<ContextChunk> Chunks,
    TimeSpan Elapsed);
