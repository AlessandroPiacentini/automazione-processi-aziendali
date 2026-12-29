namespace GECO.Omni.Memory;

/// <summary>Logical section of a parsed document (heading + body text).</summary>
public sealed record DocumentSection(
    string Text,
    string? Title = null,
    int? PageNumber = null);
