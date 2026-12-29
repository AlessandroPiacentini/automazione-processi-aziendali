namespace GECO.Omni.Memory;

/// <summary>
/// The contribution of a single document to a <see cref="ComparativeSummary"/>.
/// Contains the most relevant chunks for the comparison's focus query.
/// </summary>
/// <param name="DocumentId">Identifier of the source document.</param>
/// <param name="Title">Display title of the source document.</param>
/// <param name="SourceUri">Optional URI from which the document was ingested.</param>
/// <param name="RelevantChunks">
/// Top-K chunks most relevant to the comparison's focus query,
/// sorted by score descending.
/// </param>
public sealed record DocumentContribution(
    string DocumentId,
    string Title,
    string? SourceUri,
    IReadOnlyList<DocumentChunkResult> RelevantChunks);
