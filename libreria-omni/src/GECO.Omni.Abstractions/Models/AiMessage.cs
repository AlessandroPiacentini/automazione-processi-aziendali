using System.Text.Json.Serialization;

namespace GECO.Omni.Abstractions;

public sealed record AiMessage
{
    [JsonPropertyName("role")] public AiMessageRole Role { get; init; }
    [JsonPropertyName("content")] public string? Content { get; init; }
    [JsonPropertyName("contentParts")] public IReadOnlyList<AiContentPart>? ContentParts { get; init; }

    public static AiMessage User(string content) =>
        new() { Role = AiMessageRole.User, Content = content };

    public static AiMessage Developer(string content) =>
        new() { Role = AiMessageRole.Developer, Content = content };

    public static AiMessage Assistant(string content) =>
        new() { Role = AiMessageRole.Assistant, Content = content };

    public static AiMessage UserWithImage(
        string text, string imageUrl, AiImageDetail detail = AiImageDetail.Auto) =>
        new()
        {
            Role = AiMessageRole.User,
            ContentParts =
            [
                AiContentPart.FromText(text),
                AiContentPart.FromImageUrl(imageUrl, detail),
            ],
        };

    public static AiMessage UserWithBase64Image(
        string text, string base64, string mediaType = "image/jpeg",
        AiImageDetail detail = AiImageDetail.Auto) =>
        new()
        {
            Role = AiMessageRole.User,
            ContentParts =
            [
                AiContentPart.FromText(text),
                AiContentPart.FromBase64(base64, mediaType, detail),
            ],
        };

    public static AiMessage UserWithParts(IReadOnlyList<AiContentPart> parts) =>
        new() { Role = AiMessageRole.User, ContentParts = parts };
}
