namespace GECO.Omni.Memory.VectorStores;

/// <summary>
/// File associato a un rag-vector-store, con i dettagli di storage e stato di indicizzazione.
/// </summary>
/// <param name="FileId">Identificativo del file nel provider.</param>
/// <param name="FileName">Nome originale del file.</param>
/// <param name="Status">Stato dell'associazione file-store (raw del provider: "completed", "failed", "in_progress").</param>
/// <param name="SizeBytes">Dimensione in byte.</param>
/// <param name="CreatedAt">Data/ora di associazione allo store.</param>
public sealed record VectorStoreFileInfo(
    string FileId,
    string FileName,
    string Status,
    long SizeBytes,
    DateTimeOffset CreatedAt);
