namespace GECO.Omni.Memory.VectorStores;

/// <summary>
/// Risultato di <see cref="IRagVectorStore.GetStoreAsync"/>.
/// Indica se lo store esisteva gia' o e' stato appena creato (quando il chiamante
/// fornisce la callback di creazione).
/// </summary>
/// <param name="Store">Snapshot dello store.</param>
/// <param name="WasCreated"><see langword="true"/> se lo store e' stato creato in questa chiamata.</param>
public sealed record StoreResult(VectorStoreInfo Store, bool WasCreated);
