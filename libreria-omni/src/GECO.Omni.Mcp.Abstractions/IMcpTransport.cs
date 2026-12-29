namespace GECO.Omni.Mcp.Abstractions;

/// <summary>
/// MCP wire transport (v2). Provides a hot stream of inbound JSON-RPC messages
/// and an outbound send. The transport does NOT correlate requests with responses —
/// that's the codec's job above.
/// </summary>
public interface IMcpTransport : IAsyncDisposable
{
    /// <summary>Stable identifier for diagnostics.</summary>
    string Id { get; }

    /// <summary>Current lifecycle state. State transitions raise <see cref="StateChanged"/>.</summary>
    McpTransportState State { get; }

    /// <summary>Raised on state transitions. Subscribers should not throw; exceptions are swallowed.</summary>
    event Func<McpTransportState, ValueTask>? StateChanged;

    /// <summary>Brings the transport into <see cref="McpTransportState.Ready"/>.</summary>
    ValueTask StartAsync(CancellationToken ct);

    /// <summary>Drains pending writes and transitions to <see cref="McpTransportState.Stopped"/>.</summary>
    ValueTask StopAsync(CancellationToken ct);

    /// <summary>Outbound write. May be invoked concurrently; implementations must serialize.</summary>
    ValueTask SendAsync(JsonRpcMessage message, CancellationToken ct);

    /// <summary>
    /// Inbound hot stream. Single-consumer by design — the codec runs the loop and
    /// fans messages out to higher layers. Cancellation completes the stream.
    /// </summary>
    IAsyncEnumerable<JsonRpcMessage> ReadAllAsync(CancellationToken ct);
}

public enum McpTransportState
{
    Created,
    Starting,
    Ready,
    Faulted,
    Stopped,
}
