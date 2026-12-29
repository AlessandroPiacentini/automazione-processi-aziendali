using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GECO.Omni.Workforce.Domain;

/// <summary>
/// Redazione dei pattern sensibili prima che un testo arrivi in audit o nei log (doc 08 §7, NFR-003): token e chiavi API,
/// IBAN, numeri di carta, password dichiarate, intestazioni di autorizzazione. Meglio un falso positivo che un segreto in chiaro.
/// Non sostituisce il non mettere segreti nel contesto degli agenti: è l'ultima rete.
/// </summary>
public static partial class SecretRedactor
{
    /// <summary>Il testo che sostituisce un segreto.</summary>
    public const string Mask = "[REDATTO]";

    private static readonly HashSet<string> SensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "passwd", "pwd", "secret", "token", "api_key", "apikey", "authorization", "bearer",
        "client_secret", "access_token", "refresh_token", "private_key", "pat", "cookie", "iban", "card_number", "cvv",
    };

    /// <summary>Redige un testo libero.</summary>
    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return text ?? string.Empty;

        var result = AuthHeader().Replace(text, "$1" + Mask);
        result = KeyValueSecret().Replace(result, "$1$2" + Mask);
        result = PrivateKeyBlock().Replace(result, Mask);
        result = KnownTokens().Replace(result, Mask);
        result = Iban().Replace(result, m => IsPlausibleIban(m.Value) ? Mask : m.Value);
        result = CardNumber().Replace(result, m => PassesLuhn(m.Value) ? Mask : m.Value);
        return result;
    }

    /// <summary>Redige un valore JSON: i valori delle chiavi sensibili per intero, le stringhe con <see cref="Redact(string?)"/>.</summary>
    public static JsonElement Redact(JsonElement element)
    {
        var node = JsonNode.Parse(element.GetRawText());
        return JsonSerializer.SerializeToElement(RedactNode(node, null));
    }

    private static JsonNode? RedactNode(JsonNode? node, string? key)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonObject obj:
                var copy = new JsonObject();
                foreach (var (k, v) in obj)
                    copy[k] = RedactNode(v, k);
                return copy;
            case JsonArray arr:
                var items = new JsonArray();
                foreach (var v in arr)
                    items.Add(RedactNode(v, key));
                return items;
            default:
                if (key is not null && SensitiveKeys.Contains(key))
                    return JsonValue.Create(Mask);
                if (node is JsonValue value && value.TryGetValue<string>(out var s))
                    return JsonValue.Create(Redact(s));
                return node.DeepClone();
        }
    }

    private static bool IsPlausibleIban(string raw)
    {
        var iban = raw.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        if (iban.Length is < 15 or > 34)
            return false;
        var rearranged = iban[4..] + iban[..4];
        var remainder = 0;
        foreach (var c in rearranged)
        {
            var digits = char.IsDigit(c) ? c - '0' : c - 'A' + 10;
            if (digits is < 0 or > 35)
                return false;
            foreach (var d in digits.ToString(System.Globalization.CultureInfo.InvariantCulture))
                remainder = (remainder * 10 + (d - '0')) % 97;
        }
        return remainder == 1;
    }

    private static bool PassesLuhn(string raw)
    {
        var digits = raw.Where(char.IsDigit).Select(c => c - '0').ToArray();
        if (digits.Length is < 13 or > 19)
            return false;
        var sum = 0;
        var alt = false;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var d = digits[i];
            if (alt)
            {
                d *= 2;
                if (d > 9) d -= 9;
            }
            sum += d;
            alt = !alt;
        }
        return sum % 10 == 0;
    }

    [GeneratedRegex(@"(?i)(authorization\s*[:=]\s*(?:bearer|basic|token)?\s*)[A-Za-z0-9._~+/=\-]{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex AuthHeader();

    [GeneratedRegex(@"(?i)\b(password|passwd|pwd|secret|api[_-]?key|client[_-]?secret|access[_-]?token|refresh[_-]?token|token)(\s*[:=]\s*[""']?)[^\s""',;]{4,}", RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueSecret();

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----.*?-----END [A-Z ]*PRIVATE KEY-----", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex PrivateKeyBlock();

    // sk-ant-…, sk-…, ghp_/gho_/github_pat_…, xox[bp]-…, AKIA…, Bot token Telegram (id:35 caratteri), JWT (tre segmenti base64url).
    [GeneratedRegex(@"\b(?:sk-ant-[A-Za-z0-9_\-]{10,}|sk-[A-Za-z0-9]{20,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|xox[abprs]-[A-Za-z0-9\-]{10,}|AKIA[0-9A-Z]{16}|\d{6,12}:[A-Za-z0-9_\-]{30,50}|eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,})\b", RegexOptions.CultureInvariant)]
    private static partial Regex KnownTokens();

    [GeneratedRegex(@"\b[A-Z]{2}\d{2}(?:\s?[A-Z0-9]{4}){2,7}(?:\s?[A-Z0-9]{1,4})?\b", RegexOptions.CultureInvariant)]
    private static partial Regex Iban();

    [GeneratedRegex(@"\b(?:\d[ \-]?){13,19}\b", RegexOptions.CultureInvariant)]
    private static partial Regex CardNumber();
}
