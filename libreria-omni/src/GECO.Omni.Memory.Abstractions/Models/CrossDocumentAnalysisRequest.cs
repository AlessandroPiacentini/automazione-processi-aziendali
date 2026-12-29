namespace GECO.Omni.Memory;

/// <summary>
/// Parameters for a cross-document contradiction analysis.
/// </summary>
/// <param name="TenantId">Default tenant used for document lookup.</param>
/// <param name="DocumentIds">
/// Documents to include. Must contain at least two identifiers
/// (contradictions can only exist between different documents).
/// </param>
/// <param name="ContradictionThreshold">
/// Minimum <see cref="IContradictionClassifier"/> score for a chunk pair to be
/// reported as a conflict. Default is 0.6.
/// </param>
/// <param name="DocumentTenantOverrides">
/// Optional per-document tenant overrides (docId → tenantId).
/// When a document ID has an entry here, that tenant is used for the index lookup
/// instead of <see cref="TenantId"/>. Used when documents from multiple tenants
/// (e.g. private KB + public KB) are analysed together.
/// </param>
public sealed record CrossDocumentAnalysisRequest(
    string TenantId,
    IReadOnlyList<string> DocumentIds,
    float ContradictionThreshold = 0.6f,
    IReadOnlyDictionary<string, string>? DocumentTenantOverrides = null);
