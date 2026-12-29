using System.Text.Json.Serialization;

namespace GECO.Omni.Abstractions;

/// <summary>Tipo base astratto per tutti i tool nativi del provider LLM.</summary>
public abstract record AiTool;

/// <summary>Tool funzione custom: il provider chiama una funzione definita dall'applicazione.</summary>
public sealed record AiFunctionTool : AiTool
{
    [JsonPropertyName("name")] public string Name { get; init; } = null!;
    [JsonPropertyName("description")] public string? Description { get; init; }
    [JsonPropertyName("parametersJson")] public string? ParametersJson { get; init; }
    [JsonPropertyName("strict")] public bool Strict { get; init; }
}

/// <summary>Tool di ricerca web nativo del provider.</summary>
public sealed record AiWebSearchTool : AiTool;

/// <summary>Tool di ricerca su vector store del provider.</summary>
public sealed record AiFileSearchTool : AiTool
{
    [JsonPropertyName("vectorStoreIds")] public IReadOnlyList<string> VectorStoreIds { get; init; } = [];
}

/// <summary>Tool di esecuzione codice in sandbox del provider.</summary>
public sealed record AiCodeInterpreterTool : AiTool
{
    [JsonPropertyName("containerId")] public string? ContainerId { get; init; }
}
