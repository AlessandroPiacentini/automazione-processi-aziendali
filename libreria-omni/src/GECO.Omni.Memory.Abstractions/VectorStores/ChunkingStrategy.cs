namespace GECO.Omni.Memory.VectorStores;

/// <summary>
/// Strategia di chunking applicata da un rag-vector-store al momento dell'indicizzazione di un file.
/// Astrazione provider-agnostic: implementazioni concrete (OpenAI, ecc.) la traducono nel proprio modello.
/// </summary>
public abstract record ChunkingStrategy
{
    /// <summary>
    /// Chunking automatico gestito dal provider. Default tipici (OpenAI):
    /// 800 token per chunk, 400 token di overlap.
    /// </summary>
    public sealed record Auto : ChunkingStrategy
    {
        /// <summary>Istanza singola condivisibile (il tipo non ha stato).</summary>
        public static readonly Auto Instance = new();
    }

    /// <summary>
    /// Chunking esplicito: dimensione massima e overlap dichiarati.
    /// Vincoli OpenAI: <paramref name="OverlappingTokenCount"/> non puo' eccedere
    /// la meta' di <paramref name="MaxTokensPerChunk"/>; <paramref name="MaxTokensPerChunk"/>
    /// fra 100 e 4096.
    /// </summary>
    /// <param name="MaxTokensPerChunk">Numero massimo di token in un chunk.</param>
    /// <param name="OverlappingTokenCount">Token in overlap tra chunk consecutivi.</param>
    public sealed record Static(int MaxTokensPerChunk, int OverlappingTokenCount) : ChunkingStrategy;
}
