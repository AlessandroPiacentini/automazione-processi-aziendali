namespace GECO.Omni.Memory.VectorStores;

/// <summary>
/// Richiesta di upload di un singolo file verso un rag-vector-store, con i parametri
/// di indicizzazione opzionali (<paramref name="Attributes"/> per metadata-filtering nella
/// search, <paramref name="ChunkingStrategy"/> per controllare la segmentazione).
/// </summary>
/// <param name="FileName">Nome del file come verra' archiviato.</param>
/// <param name="Size">Dimensione in byte (per progress reporting).</param>
/// <param name="Data">Stream del contenuto. Sara' consumato dall'implementazione.</param>
/// <param name="Purpose">Scopo di storage. Default <see cref="FilePurpose.Assistants"/>.</param>
/// <param name="Attributes">
/// Metadata key-value attribuiti al file dentro lo store. Ogni valore e' un JSON atom serializzato
/// come stringa (es. <c>"\"foo\""</c>, <c>"42"</c>, <c>"true"</c>). L'implementazione del provider lo
/// converte nel formato nativo (per OpenAI: <c>BinaryData</c>). Vincoli specifici del provider
/// (OpenAI: max 16 chiavi per file). Usato per filtrare la search.
/// </param>
/// <param name="ChunkingStrategy">
/// Strategia di chunking. <see langword="null"/> equivale a <see cref="ChunkingStrategy.Auto"/>.
/// </param>
public sealed record VectorStoreUploadRequest(
    string FileName,
    long Size,
    Stream Data,
    FilePurpose Purpose = FilePurpose.Assistants,
    IDictionary<string, string>? Attributes = null,
    ChunkingStrategy? ChunkingStrategy = null);
