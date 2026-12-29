namespace GECO.Omni.Memory.VectorStores;

/// <summary>
/// Snapshot di un rag-vector-store remoto: id, nome, conteggi file, stato, lifecycle.
/// </summary>
/// <param name="Id">Identificativo dello store nel provider.</param>
/// <param name="Name">Nome user-friendly dello store.</param>
/// <param name="TotalFiles">Numero totale di file associati.</param>
/// <param name="CompletedFiles">File indicizzati con successo.</param>
/// <param name="FailedFiles">File la cui indicizzazione e' fallita.</param>
/// <param name="InProgressFiles">File ancora in indicizzazione.</param>
/// <param name="Status">Stato corrente dello store (stringa raw del provider).</param>
/// <param name="CreatedAt">Data/ora di creazione dello store.</param>
/// <param name="ExpiresAt">Data/ora di scadenza (se applicabile).</param>
public sealed record VectorStoreInfo(
    string Id,
    string Name,
    int TotalFiles,
    int CompletedFiles,
    int FailedFiles,
    int InProgressFiles,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt);
