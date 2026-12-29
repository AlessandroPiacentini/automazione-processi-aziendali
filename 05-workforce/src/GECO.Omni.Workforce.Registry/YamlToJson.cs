using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace GECO.Omni.Workforce.Registry;

/// <summary>
/// Da YAML a <see cref="JsonNode"/> con i tipi giusti: uno scalare <b>senza virgolette</b> è booleano, intero, decimale, null o
/// stringa secondo il suo aspetto; uno fra virgolette o a blocco (<c>&gt;</c>, <c>|</c>) è sempre una stringa. Serve perché lo schema
/// del manifest distingue <c>150000</c> da <c>"150000"</c>. Alias e ancore sono rifiutati: un manifest è dato, non un programma.
/// </summary>
public static partial class YamlToJson
{
    /// <summary>Legge un documento YAML come <see cref="JsonNode"/>; <see cref="FormatException"/> se non è valido o usa ancore/alias.</summary>
    public static JsonNode? Parse(string yaml)
    {
        var stream = new YamlStream();
        try
        {
            using var reader = new StringReader(yaml);
            stream.Load(reader);
        }
        catch (YamlException ex)
        {
            throw new FormatException($"YAML non valido (riga {ex.Start.Line}): {ex.Message}", ex);
        }

        if (stream.Documents.Count != 1)
            throw new FormatException($"Attesi un documento YAML, trovati {stream.Documents.Count}.");
        return Convert(stream.Documents[0].RootNode);
    }

    private static JsonNode? Convert(YamlNode node)
    {
        if (!node.Anchor.IsEmpty) // un alias punta a un nodo ancorato: rifiutando le ancore si rifiutano anche gli alias
            throw new FormatException("Ancore e alias YAML non sono ammessi.");

        switch (node)
        {
            case YamlMappingNode map:
                var obj = new JsonObject();
                foreach (var (key, value) in map.Children)
                {
                    if (key is not YamlScalarNode k || k.Value is null)
                        throw new FormatException("Le chiavi YAML devono essere stringhe.");
                    if (obj.ContainsKey(k.Value))
                        throw new FormatException($"Chiave duplicata: '{k.Value}'.");
                    obj[k.Value] = Convert(value);
                }
                return obj;
            case YamlSequenceNode seq:
                var arr = new JsonArray();
                foreach (var item in seq.Children)
                    arr.Add(Convert(item));
                return arr;
            case YamlScalarNode scalar:
                return Scalar(scalar);
            default:
                throw new FormatException("Nodo YAML non supportato.");
        }
    }

    private static JsonNode? Scalar(YamlScalarNode s)
    {
        var text = s.Value ?? string.Empty;
        if (s.Style != ScalarStyle.Plain)
            return JsonValue.Create(text);

        if (text.Length == 0 || text is "~" or "null" or "Null" or "NULL")
            return null;
        if (text is "true" or "True" or "TRUE")
            return JsonValue.Create(true);
        if (text is "false" or "False" or "FALSE")
            return JsonValue.Create(false);
        if (IntegerPattern().IsMatch(text) && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l))
            return JsonValue.Create(l);
        if (DecimalPattern().IsMatch(text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
            return JsonValue.Create(d);
        return JsonValue.Create(text);
    }

    [GeneratedRegex(@"\A[-+]?(0|[1-9][0-9]*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex IntegerPattern();

    [GeneratedRegex(@"\A[-+]?(0|[1-9][0-9]*)\.[0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex DecimalPattern();
}
