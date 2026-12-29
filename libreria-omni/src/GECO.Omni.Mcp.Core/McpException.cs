using GECO.Omni.Mcp.Abstractions;

namespace GECO.Omni.Mcp.Core;

/// <summary>
/// Exception carrying a JSON-RPC error payload. Thrown by the codec when a
/// peer returns an error response; convertible back to a <see cref="JsonRpcError"/>
/// for re-emission.
/// </summary>
public sealed class McpException : Exception
{
    public int Code { get; }
    public object? ErrorData { get; }

    public McpException(int code, string message, object? errorData = null)
        : base(message)
    {
        Code      = code;
        ErrorData = errorData;
    }

    public JsonRpcError ToError() =>
        new(Code, Message, ErrorData is null ? null : JsonRpcCodec.ToElement(ErrorData));

    public static McpException ParseError(string message)     => new(JsonRpcErrorCodes.ParseError, message);
    public static McpException InvalidRequest(string message) => new(JsonRpcErrorCodes.InvalidRequest, message);
    public static McpException MethodNotFound(string method)  => new(JsonRpcErrorCodes.MethodNotFound, $"Method not found: {method}");
    public static McpException InvalidParams(string message)  => new(JsonRpcErrorCodes.InvalidParams, message);
    public static McpException Internal(string message)       => new(JsonRpcErrorCodes.InternalError, message);
    public static McpException ToolNotFound(string tool)      => new(JsonRpcErrorCodes.ToolNotFound, $"Tool not found: {tool}");
    public static McpException PolicyDenied(string reason)    => new(JsonRpcErrorCodes.PolicyDenied, reason);
}
