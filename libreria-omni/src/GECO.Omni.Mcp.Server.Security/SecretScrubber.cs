using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GECO.Omni.Mcp.Server.Security;

/// <summary>
/// Replaces likely-sensitive values in a JSON payload with <c>"[REDACTED]"</c>.
/// Tuned conservatively: matches by property name patterns (password, secret,
/// token, key, pwd, connection, authorization) AND by value patterns
/// (Bearer prefix, JWT-shape, PEM block markers).
/// </summary>
public sealed class SecretScrubber
{
    private static readonly Regex KeyPattern   = new(@"(?i)(password|secret|token|api[-_]?key|pwd|connection|authorization|bearer|pat)", RegexOptions.Compiled, TimeSpan.FromMilliseconds(50));
    private static readonly Regex BearerPattern = new(@"^\s*Bearer\s+\S+", RegexOptions.Compiled, TimeSpan.FromMilliseconds(50));
    private static readonly Regex JwtPattern    = new(@"^[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+$", RegexOptions.Compiled, TimeSpan.FromMilliseconds(50));
    private static readonly Regex PemPattern    = new(@"-----BEGIN [A-Z ]+-----", RegexOptions.Compiled, TimeSpan.FromMilliseconds(50));

    public const string Placeholder = "[REDACTED]";

    public JsonElement Scrub(JsonElement input)
    {
        var node = JsonNode.Parse(input.GetRawText());
        ScrubNode(node, parentKey: null);
        return node is null
            ? JsonDocument.Parse("null").RootElement
            : JsonDocument.Parse(node.ToJsonString()).RootElement;
    }

    private void ScrubNode(JsonNode? node, string? parentKey)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var kvp in obj.ToList())
                {
                    if (kvp.Value is JsonValue && IsSensitiveKey(kvp.Key))
                        obj[kvp.Key] = Placeholder;
                    else
                        ScrubNode(kvp.Value, kvp.Key);
                }
                break;
            case JsonArray arr:
                foreach (var item in arr) ScrubNode(item, parentKey);
                break;
            case JsonValue val when val.TryGetValue<string>(out var s):
                if (IsSensitiveValue(s) || (parentKey is not null && IsSensitiveKey(parentKey)))
                    val.ReplaceWith(Placeholder);
                break;
        }
    }

    private static bool IsSensitiveKey(string key)   => KeyPattern.IsMatch(key);
    private static bool IsSensitiveValue(string val) => BearerPattern.IsMatch(val) || JwtPattern.IsMatch(val) || PemPattern.IsMatch(val);
}
