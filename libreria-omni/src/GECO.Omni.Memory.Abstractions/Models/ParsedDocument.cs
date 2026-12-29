namespace GECO.Omni.Memory;

/// <summary>Result of parsing a binary document stream into structured text.</summary>
public sealed record ParsedDocument(
    string Title,
    string FullText,
    IReadOnlyList<DocumentSection> Sections);
