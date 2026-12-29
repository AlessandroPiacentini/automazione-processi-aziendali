using System.Text.Json.Serialization;

namespace GECO.Omni.Abstractions;

public enum AiStreamingUpdateKind { ResponseCreated, TextDelta, ToolCallDone, Done, Other }

public sealed record AiStreamingUpdate
{
    [JsonPropertyName("kind")] public AiStreamingUpdateKind Kind { get; init; }
    [JsonPropertyName("responseId")] public string? ResponseId { get; init; }
    [JsonPropertyName("textDelta")] public string? TextDelta { get; init; }
    [JsonPropertyName("toolCall")] public AiToolCall? ToolCall { get; init; }
}
