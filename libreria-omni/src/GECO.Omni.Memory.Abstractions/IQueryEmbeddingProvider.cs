namespace GECO.Omni.Memory;

/// <summary>
/// Capacità opzionale di un <see cref="IEmbeddingProvider"/>: distingue l'embedding di una <i>domanda</i> da quello di un
/// <i>documento</i> (modelli asimmetrici, per esempio Cohere via Bedrock con <c>input_type=search_query</c>). Chi cerca
/// (tool di ricerca, recall) usa questo metodo se il provider lo offre, altrimenti <see cref="IEmbeddingProvider.EmbedAsync"/>.
/// </summary>
public interface IQueryEmbeddingProvider
{
    /// <summary>Embedding di una domanda di ricerca.</summary>
    /// <exception cref="MemoryEmbeddingException">Errore del provider, timeout o contenuto non supportato.</exception>
    Task<float[]> EmbedQueryAsync(string queryText, CancellationToken ct = default);
}
