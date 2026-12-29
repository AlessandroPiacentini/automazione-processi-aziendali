using System.Text.Json.Serialization;

namespace GECO.Omni.Abstractions;

public enum AiToolChoiceKind { Auto, None, Required, Function }

public sealed record AiToolChoice
{
    [JsonPropertyName("kind")] public AiToolChoiceKind Kind { get; init; }
    [JsonPropertyName("functionName")] public string? FunctionName { get; init; }

    public static AiToolChoice Auto => new() { Kind = AiToolChoiceKind.Auto };
    public static AiToolChoice None => new() { Kind = AiToolChoiceKind.None };
    public static AiToolChoice Required => new() { Kind = AiToolChoiceKind.Required };

    public static AiToolChoice Function(string functionName) =>
        new() { Kind = AiToolChoiceKind.Function, FunctionName = functionName };
}
