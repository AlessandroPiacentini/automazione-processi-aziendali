namespace GECO.Omni.Memory;

/// <summary>Outcome of a document ingestion operation.</summary>
public sealed record DocumentIngestionResult(
    string DocumentId,
    int ChunkCount,
    bool WasUpdated);
