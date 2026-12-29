namespace GECO.Omni.Memory;

/// <summary>
/// Result of a cross-document comparison produced by
/// <see cref="IDocumentAnalysisService.CompareAsync"/>.
/// </summary>
/// <param name="FocusQuery">The question or topic that drove the comparison.</param>
/// <param name="Documents">
/// Per-document contributions listing the most relevant chunks for the focus query,
/// in the same order as <see cref="CrossDocumentCompareRequest.DocumentIds"/>.
/// </param>
/// <param name="Elapsed">Wall-clock time spent building the comparison.</param>
public sealed record ComparativeSummary(
    string FocusQuery,
    IReadOnlyList<DocumentContribution> Documents,
    TimeSpan Elapsed);
