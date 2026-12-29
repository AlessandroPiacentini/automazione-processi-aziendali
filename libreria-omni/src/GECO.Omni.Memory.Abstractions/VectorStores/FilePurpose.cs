namespace GECO.Omni.Memory.VectorStores;

/// <summary>
/// Scopo del file caricato su uno storage provider-managed (es. OpenAI Files API).
/// Determina come il file viene trattato dalla piattaforma sottostante.
/// </summary>
public enum FilePurpose
{
    /// <summary>File usato dagli Assistants e dai Vector Stores per file_search.</summary>
    Assistants,

    /// <summary>File per fine-tuning di modelli.</summary>
    FineTune,

    /// <summary>File per elaborazione batch.</summary>
    Batch,

    /// <summary>File immagine per input vision.</summary>
    Vision,

    /// <summary>Dati utente generici.</summary>
    UserData
}
