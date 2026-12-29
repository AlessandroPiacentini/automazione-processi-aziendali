using System.Text.Json.Serialization;

namespace GECO.Omni.Abstractions;

public enum AiContentPartKind { Text, Image }

public enum AiImageDetail { Auto, Low, High }

public sealed record AiContentPart
{
    [JsonPropertyName("kind")] public AiContentPartKind Kind { get; init; }
    [JsonPropertyName("text")] public string? Text { get; init; }
    [JsonPropertyName("imageUrl")] public string? ImageUrl { get; init; }
    [JsonPropertyName("imageBase64")] public string? ImageBase64 { get; init; }
    [JsonPropertyName("imageMediaType")] public string? ImageMediaType { get; init; }
    [JsonPropertyName("detail")] public AiImageDetail Detail { get; init; } = AiImageDetail.Auto;

    public static AiContentPart FromText(string text) =>
        new() { Kind = AiContentPartKind.Text, Text = text };

    public static AiContentPart FromImageUrl(string url, AiImageDetail detail = AiImageDetail.Auto) =>
        new() { Kind = AiContentPartKind.Image, ImageUrl = url, Detail = detail };

    public static AiContentPart FromBase64(
        string base64, string mediaType = "image/jpeg", AiImageDetail detail = AiImageDetail.Auto) =>
        new()
        {
            Kind = AiContentPartKind.Image,
            ImageBase64 = base64,
            ImageMediaType = mediaType,
            Detail = detail,
        };
}
