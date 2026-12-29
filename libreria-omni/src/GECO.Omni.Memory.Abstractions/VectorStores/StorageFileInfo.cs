namespace GECO.Omni.Memory.VectorStores;

/// <summary>
/// File presente nello storage del provider (es. OpenAI Files API),
/// indipendentemente dall'associazione a un vector store.
/// </summary>
/// <param name="FileId">Identificativo del file nel provider.</param>
/// <param name="FileName">Nome originale del file.</param>
/// <param name="SizeBytes">Dimensione in byte.</param>
/// <param name="Purpose">Scopo del file (stringa raw del provider).</param>
/// <param name="Status">Stato corrente del file (stringa raw del provider).</param>
/// <param name="CreatedAt">Data/ora di caricamento.</param>
public sealed record StorageFileInfo(
    string FileId,
    string FileName,
    long SizeBytes,
    string Purpose,
    string Status,
    DateTimeOffset CreatedAt);
