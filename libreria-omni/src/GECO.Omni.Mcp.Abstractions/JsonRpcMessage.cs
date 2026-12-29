using System.Text.Json;
using System.Text.Json.Serialization;

namespace GECO.Omni.Mcp.Abstractions;

/// <summary>
/// JSON-RPC 2.0 envelope as used by the Model Context Protocol.
/// Same shape covers requests, notifications, responses and errors —
/// disambiguated by the combination of <see cref="Id"/>, <see cref="Method"/>,
/// <see cref="Result"/> and <see cref="Error"/>.
/// </summary>
public sealed record JsonRpcMessage(
    [property: JsonPropertyName("jsonrpc")] string JsonRpc,
    [property: JsonPropertyName("id")]      JsonElement? Id,
    [property: JsonPropertyName("method")]  string? Method,
    [property: JsonPropertyName("params")]  JsonElement? Params,
    [property: JsonPropertyName("result")]  JsonElement? Result,
    [property: JsonPropertyName("error")]   JsonRpcError? Error)
{
    public const string Version = "2.0";

    // Questi sono helper di comodo, NON parte del wire format JSON-RPC: vanno
    // esclusi dalla serializzazione, altrimenti finiscono come campi extra
    // ("isRequest"/"isNotification"/"isResponse") e i client MCP con validazione
    // stretta (Zod, es. Claude Code) rifiutano il messaggio come "unrecognized keys".
    /// <summary>A request expects a response correlated by <see cref="Id"/>.</summary>
    [JsonIgnore] public bool IsRequest      => Id is not null && Method is not null;
    /// <summary>A notification has a method but no id — fire-and-forget.</summary>
    [JsonIgnore] public bool IsNotification => Id is null    && Method is not null;
    /// <summary>A response correlates by <see cref="Id"/> and carries either Result or Error.</summary>
    [JsonIgnore] public bool IsResponse     => Id is not null && Method is null;

    public static JsonRpcMessage Request(JsonElement id, string method, JsonElement? @params = null) =>
        new(Version, id, method, @params, null, null);

    public static JsonRpcMessage Notification(string method, JsonElement? @params = null) =>
        new(Version, null, method, @params, null, null);

    public static JsonRpcMessage Success(JsonElement id, JsonElement result) =>
        new(Version, id, null, null, result, null);

    public static JsonRpcMessage Failure(JsonElement id, JsonRpcError error) =>
        new(Version, id, null, null, null, error);
}

/// <summary>JSON-RPC 2.0 error object.</summary>
public sealed record JsonRpcError(
    [property: JsonPropertyName("code")]    int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")]    JsonElement? Data);

/// <summary>Standard JSON-RPC 2.0 error codes (plus MCP-specific extensions).</summary>
public static class JsonRpcErrorCodes
{
    public const int ParseError     = -32700;
    public const int InvalidRequest = -32600;
    public const int MethodNotFound = -32601;
    public const int InvalidParams  = -32602;
    public const int InternalError  = -32603;

    // MCP-specific
    public const int ToolNotFound       = -32000;
    public const int ToolExecutionError = -32001;
    public const int PolicyDenied       = -32002;
    public const int InvalidSession     = -32003;
}
