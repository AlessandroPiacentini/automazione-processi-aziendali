namespace GECO.Omni.Memory.VectorStores;

/// <summary>
/// Contratto generico per un rag-vector-store remoto provider-managed.
/// Modella i tre layer logici di un sistema RAG file-based:
/// <list type="bullet">
///   <item><description>Storage: file fisici caricati sul provider.</description></item>
///   <item><description>Store lifecycle: creazione, lookup, rinomina, eliminazione degli store semantici.</description></item>
///   <item><description>Store file association: associazione tra file e store con attributes e chunking strategy.</description></item>
/// </list>
/// Operazioni composite combinano i tre layer (upload+index, replace+index, delete-completely).
/// L'embedding e' eseguito server-side dal provider: <c>IEmbeddingProvider</c> non e' coinvolto in questo contratto.
/// Implementazione corrente: <c>OpenAiVectorStore</c> in <c>GECO.Omni.Memory.VectorStores.OpenAi</c>.
/// </summary>
public interface IRagVectorStore
{
    // ─── STORAGE (file CRUD sul provider) ────────────────────────────────

    /// <summary>Carica un file nello storage del provider con lo scopo indicato.</summary>
    Task<StorageFileInfo> UploadToStorageAsync(
        Stream data, string fileName, FilePurpose purpose, CancellationToken ct = default);

    /// <summary>Elenca tutti i file nello storage, opzionalmente filtrati per scopo.</summary>
    Task<IReadOnlyList<StorageFileInfo>> ListStorageFilesAsync(
        FilePurpose? purpose = null, CancellationToken ct = default);

    /// <summary>Restituisce le info di un singolo file dallo storage. <see langword="null"/> se non esiste.</summary>
    Task<StorageFileInfo?> GetStorageFileInfoAsync(string fileId, CancellationToken ct = default);

    /// <summary>Elimina un file dallo storage. NON rimuove eventuali associazioni a vector store.</summary>
    Task DeleteFromStorageAsync(string fileId, CancellationToken ct = default);

    /// <summary>
    /// Scarica il contenuto di un file dallo storage. Implementazioni possono restringere
    /// quali purpose sono scaricabili (es. OpenAI: solo <c>assistants_output</c>).
    /// </summary>
    Task<(byte[] Content, string FileName)?> DownloadFromStorageAsync(
        string fileId, CancellationToken ct = default);

    // ─── STORE LIFECYCLE ─────────────────────────────────────────────────

    /// <summary>Crea un nuovo store con il nome indicato.</summary>
    Task<VectorStoreInfo> CreateStoreAsync(string name, CancellationToken ct = default);

    /// <summary>
    /// Restituisce i dettagli di uno store. Se non esiste (404) e <paramref name="getCreationName"/>
    /// e' fornito, lo ricrea con quel nome. <see cref="StoreResult.WasCreated"/> indica l'esito.
    /// </summary>
    Task<StoreResult?> GetStoreAsync(
        string vsId, Func<string>? getCreationName = null, CancellationToken ct = default);

    /// <summary>Lista tutti gli store disponibili nel provider.</summary>
    Task<IReadOnlyList<VectorStoreInfo>> ListStoresAsync(CancellationToken ct = default);

    /// <summary>
    /// Elimina uno store e tutte le sue associazioni file/store.
    /// I file fisici nello storage NON vengono eliminati.
    /// </summary>
    Task DeleteStoreAsync(string vsId, CancellationToken ct = default);

    /// <summary>Rinomina uno store esistente.</summary>
    Task RenameStoreAsync(string vsId, string newName, CancellationToken ct = default);

    // ─── STORE FILE ASSOCIATION ──────────────────────────────────────────

    /// <summary>
    /// Associa un file (gia' nello storage) a uno store, opzionalmente con
    /// <paramref name="attributes"/> per filterable search e una <paramref name="chunkingStrategy"/>
    /// esplicita. Attende l'indicizzazione e restituisce lo stato finale.
    /// </summary>
    Task<string> AddFileToStoreAsync(
        string vsId,
        string fileId,
        IDictionary<string, string>? attributes = null,
        ChunkingStrategy? chunkingStrategy = null,
        CancellationToken ct = default);

    /// <summary>
    /// Legge i metadata <c>attributes</c> attualmente associati a un file in uno store.
    /// <see langword="null"/> se il file non esiste nello store.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>?> GetFileAttributesInStoreAsync(
        string vsId, string fileId, CancellationToken ct = default);

    /// <summary>
    /// Aggiorna i metadata <c>attributes</c> su un file associato a uno store.
    /// Se <paramref name="mergeWithExisting"/> e' true, il merge e' lato client (read-modify-write).
    /// </summary>
    Task UpdateFileAttributesInStoreAsync(
        string vsId,
        string fileId,
        IDictionary<string, string> attributes,
        bool mergeWithExisting = false,
        CancellationToken ct = default);

    /// <summary>
    /// Rimuove l'associazione di un file dal vector store. Il file resta nello storage.
    /// </summary>
    Task RemoveFileFromStoreAsync(string vsId, string fileId, CancellationToken ct = default);

    /// <summary>Lista i file associati a un vector store (con dettagli da Storage API).</summary>
    Task<IReadOnlyList<VectorStoreFileInfo>> ListStoreFilesAsync(
        string vsId, CancellationToken ct = default);

    /// <summary>
    /// Rimuove dal vector store tutti i file con stato Failed o Cancelled.
    /// Restituisce il numero di file rimossi.
    /// </summary>
    Task<int> PurgeFailedFromStoreAsync(string vsId, CancellationToken ct = default);

    // ─── OPERAZIONI COMPOSITE ────────────────────────────────────────────

    /// <summary>
    /// Carica una lista di file nello storage e li aggiunge al vector store con
    /// progress callback e polling dell'indicizzazione.
    /// </summary>
    Task<IReadOnlyList<VectorStoreFileInfo>> UploadAndIndexAsync(
        string vsId,
        IReadOnlyList<VectorStoreUploadRequest> files,
        IProgress<(int Done, int Total, string File)>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// Composito file-level: trova un file nello store per <paramref name="existingFileName"/>,
    /// lo rimuove (storage + associazione) e ne carica uno nuovo. Se
    /// <paramref name="preserveExistingAttributes"/> e' true, gli attributes del vecchio file
    /// vengono mergiati col nuovo prima della delete.
    /// </summary>
    Task<VectorStoreFileInfo> ReplaceAndIndexAsync(
        string vsId,
        string existingFileName,
        VectorStoreUploadRequest newFile,
        bool preserveExistingAttributes = false,
        CancellationToken ct = default);

    /// <summary>
    /// Composito attribute-level: trova il file in <paramref name="vsId"/> per nome
    /// (case-insensitive) e ne aggiorna gli <paramref name="attributes"/>. Utile per backfill
    /// di metadata senza re-upload ne' re-embedding. <see langword="null"/> se il file non esiste.
    /// </summary>
    Task<VectorStoreFileInfo?> UpdateAttributesByFileNameAsync(
        string vsId,
        string fileName,
        IDictionary<string, string> attributes,
        bool mergeWithExisting = false,
        CancellationToken ct = default);

    /// <summary>
    /// Rimuove un file dal vector store E lo elimina dallo storage del provider.
    /// </summary>
    Task DeleteFileCompletelyAsync(string vsId, string fileId, CancellationToken ct = default);
}
