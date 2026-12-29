using System.Text.Json;
using System.Text.Json.Serialization;

namespace GECO.Omni.Workforce.Domain;

/// <summary>
/// La forma su disco e sul filo di un <see cref="BusMessage"/>: l'envelope del doc 07 §1 (<c>docs/workforce/schemas/message.schema.json</c>),
/// con indirizzi e tipi come stringhe. Una sola definizione, usata da bus, API del bus e Gateway.
/// </summary>
public static class BusMessageJson
{
    private static readonly JsonSerializerOptions Options = Build();

    /// <summary>Serializza il messaggio.</summary>
    public static string Serialize(BusMessage message) => JsonSerializer.Serialize(message, Options);

    /// <summary>Legge un messaggio; lancia <see cref="JsonException"/> se il contenuto non è un messaggio valido.</summary>
    public static BusMessage Deserialize(string json) =>
        JsonSerializer.Deserialize<BusMessage>(json, Options) ?? throw new JsonException("Messaggio vuoto.");

    private static JsonSerializerOptions Build()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false,
        };
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        o.Converters.Add(new AddressConverter());
        return o;
    }

    private sealed class AddressConverter : JsonConverter<BusAddress>
    {
        public override BusAddress Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            BusAddress.TryParse(reader.GetString()) ?? throw new JsonException("Indirizzo non valido.");

        public override void Write(Utf8JsonWriter writer, BusAddress value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}
