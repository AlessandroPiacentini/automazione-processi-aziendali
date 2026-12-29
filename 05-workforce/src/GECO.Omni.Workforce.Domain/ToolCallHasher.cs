using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GECO.Omni.Workforce.Domain;

/// <summary>
/// Hash canonico degli argomenti di una tool call: serve a legare un'approvazione a <b>quella</b> chiamata (FR-052).
/// Le chiavi degli oggetti sono ordinate e lo spazio bianco non conta, così lo stesso contenuto dà lo stesso hash comunque
/// sia stato serializzato; cambiare un solo valore cambia l'hash.
/// </summary>
public static class ToolCallHasher
{
    /// <summary>SHA-256 esadecimale della forma canonica di <paramref name="input"/>.</summary>
    public static string Hash(JsonElement input)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
            WriteCanonical(input, w);
        return Convert.ToHexString(SHA256.HashData(stream.ToArray()));
    }

    /// <summary>L'hash di «nessun argomento».</summary>
    public static string HashNone() => Hash(default);

    private static void WriteCanonical(JsonElement e, Utf8JsonWriter w)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                w.WriteStartObject();
                foreach (var p in e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    w.WritePropertyName(p.Name);
                    WriteCanonical(p.Value, w);
                }
                w.WriteEndObject();
                break;
            case JsonValueKind.Array:
                w.WriteStartArray();
                foreach (var item in e.EnumerateArray())
                    WriteCanonical(item, w);
                w.WriteEndArray();
                break;
            case JsonValueKind.Undefined:
                w.WriteNullValue();
                break;
            default:
                e.WriteTo(w);
                break;
        }
    }
}
