namespace GECO.Omni.Memory;

/// <summary>
/// Parameters for a comparative analysis across multiple documents on a specific topic.
/// </summary>
/// <param name="TenantId">Tenant whose documents are compared.</param>
/// <param name="DocumentIds">
/// Ordered list of document identifiers to include in the comparison.
/// </param>
/// <param name="FocusQuery">
/// The question or topic used to retrieve the most relevant chunks from each document.
/// </param>
/// <param name="TopKPerDocument">
/// Maximum number of chunks to retrieve per document. Default is 3.
/// </param>
public sealed record CrossDocumentCompareRequest(
    string TenantId,
    IReadOnlyList<string> DocumentIds,
    string FocusQuery,
    int TopKPerDocument = 3);
