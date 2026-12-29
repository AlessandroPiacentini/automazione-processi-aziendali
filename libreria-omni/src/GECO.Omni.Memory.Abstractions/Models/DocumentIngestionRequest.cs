namespace GECO.Omni.Memory;

/// <summary>
/// Request to ingest a pre-parsed document (or plain-text content) into memory.
/// For binary formats (PDF, DOCX, HTML…) use <c>IDocumentMemoryService.IngestStreamAsync</c>
/// which pipes the stream through <c>IDocumentParser</c> first.
/// </summary>
public sealed record DocumentIngestionRequest(
    MemoryScope Scope,
    string Title,
    string Text,
    string MimeType = "text/plain",
    string? SourceUri = null,
    string? Category = "document",
    IReadOnlyList<string>? Tags = null,
    ChunkingOptions? ChunkingPolicy = null,
    IReadOnlyDictionary<string, System.Text.Json.JsonElement>? ExtraMetadata = null);
