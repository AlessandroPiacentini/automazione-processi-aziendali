namespace GECO.Omni.Memory;

/// <summary>
/// Result of a cross-document contradiction analysis produced by
/// <see cref="IDocumentAnalysisService.FindContradictionsAsync"/>.
/// </summary>
/// <param name="Conflicts">
/// Detected conflicts, sorted by <see cref="CrossDocumentConflict.ContradictionScore"/>
/// descending (strongest contradiction first).
/// </param>
/// <param name="Elapsed">Wall-clock time spent producing the report.</param>
public sealed record CrossDocumentContradictionReport(
    IReadOnlyList<CrossDocumentConflict> Conflicts,
    TimeSpan Elapsed);
