using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using GECO.Omni.Mcp.Abstractions;

namespace GECO.Omni.Mcp.Core;

/// <summary>
/// JSON serialization helpers for MCP messages. Uses a single shared
/// <see cref="JsonSerializerOptions"/> tuned for the protocol (camelCase, ignore nulls).
/// </summary>
public static class JsonRpcCodec
{
    /// <summary>Shared serializer options for MCP JSON-RPC messages.</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        // Resolver esplicito: senza questo, in processi dove la reflection-by-default
        // di System.Text.Json non e' attiva (es. host ASP.NET con certi feature switch),
        // serializzare tipi anonimi come `new { tools = ... }` in tools/list fallisce con
        // "JsonSerializerOptions ... must specify a TypeInfoResolver". Impostarlo rende il
        // comportamento indipendente dal contesto di hosting (stdio o http-sse).
        TypeInfoResolver               = new DefaultJsonTypeInfoResolver(),
        PropertyNamingPolicy           = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition         = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        WriteIndented                  = false,
        PropertyNameCaseInsensitive    = true,
    };

    public static string Serialize(JsonRpcMessage message) =>
        JsonSerializer.Serialize(message, Options);

    /// <summary>
    /// Una notifica: un messaggio senza <c>id</c>, al quale nessuno risponde. L'assenza dell'id
    /// non è un dettaglio di forma — è ciò che distingue una notizia da una domanda, e un client
    /// che ricevesse un id resterebbe in attesa di una risposta che non arriva.
    /// </summary>
    public static string SerializeNotification(string method, object? parametri) =>
        Serialize(new JsonRpcMessage(
            JsonRpcMessage.Version,
            Id: null,
            Method: method,
            Params: parametri is null ? null : ToElement(parametri),
            Result: null,
            Error: null));

    public static JsonRpcMessage Deserialize(string json) =>
        JsonSerializer.Deserialize<JsonRpcMessage>(json, Options)
            ?? throw new FormatException("Empty JSON-RPC payload");

    public static JsonElement ToElement<T>(T value) =>
        JsonSerializer.SerializeToElement(value, Options);

    public static T? FromElement<T>(JsonElement element) =>
        JsonSerializer.Deserialize<T>(element, Options);
}
