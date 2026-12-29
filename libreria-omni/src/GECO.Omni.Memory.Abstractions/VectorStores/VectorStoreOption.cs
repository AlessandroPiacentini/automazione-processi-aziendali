namespace GECO.Omni.Memory.VectorStores;

/// <summary>
/// Identifica un vector store di un tenant con il suo display name, usato come
/// option di selezione in UI (es. dropdown nella chat per scegliere il VS attivo).
/// </summary>
/// <param name="OpenAiId">Identificativo dello store nel provider (es. <c>vs_abc123</c> per OpenAI).</param>
/// <param name="DisplayName">Nome user-friendly mostrato in UI.</param>
public sealed record VectorStoreOption(string OpenAiId, string DisplayName);
