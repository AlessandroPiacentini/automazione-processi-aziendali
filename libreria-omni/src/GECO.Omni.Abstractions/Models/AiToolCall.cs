using System.Text.Json.Serialization;

namespace GECO.Omni.Abstractions;

public sealed record AiToolCall
{
    [JsonPropertyName("functionName")] public string FunctionName { get; init; } = null!;
    [JsonPropertyName("callId")] public string CallId { get; init; } = null!;
    [JsonPropertyName("argumentsJson")] public string ArgumentsJson { get; init; } = null!;
}

public sealed record AiFunctionCallOutput
{
    [JsonPropertyName("callId")] public string CallId { get; init; } = null!;
    [JsonPropertyName("outputJson")] public string OutputJson { get; init; } = null!;

    public static AiFunctionCallOutput From(string callId, string outputJson) =>
        new() { CallId = callId, OutputJson = outputJson };
}
