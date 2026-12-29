using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using GECO.Omni.Mcp.Abstractions;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Mcp.Core;

/// <summary>
/// Reads from a transport and correlates JSON-RPC requests with responses by id.
/// Single instance per transport; both client- and server-side engines share this peer.
/// </summary>
/// <remarks>
/// Distinction with the v1 <c>McpServerConnection</c>: this class has no MCP
/// protocol semantics — it only does JSON-RPC request/response correlation. Higher
/// layers (handshake, tool dispatch) sit on top.
/// </remarks>
public sealed class McpPeer : IAsyncDisposable
{
    private readonly IMcpTransport _transport;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly Channel<JsonRpcMessage> _inbound = Channel.CreateUnbounded<JsonRpcMessage>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });

    private CancellationTokenSource? _cts;
    private Task? _readLoop;
    private long _nextId;

    public McpPeer(IMcpTransport transport, ILogger logger)
    {
        _transport = transport;
        _logger    = logger;
    }

    public string TransportId => _transport.Id;
    public McpTransportState State => _transport.State;

    /// <summary>Starts the read loop. Must be called after the transport is started.</summary>
    public void Start(CancellationToken ct)
    {
        if (_readLoop is not null) throw new InvalidOperationException("Peer already started");
        _cts      = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _readLoop = Task.Run(() => ReadLoopAsync(_cts.Token), _cts.Token);
    }

    /// <summary>Stream of inbound requests and notifications (responses are routed to pending TCS).</summary>
    public IAsyncEnumerable<JsonRpcMessage> ReadRequestsAsync(CancellationToken ct) =>
        _inbound.Reader.ReadAllAsync(ct);

    /// <summary>Sends a request and awaits the correlated response.</summary>
    public async Task<JsonElement> RequestAsync(string method, JsonElement? @params, CancellationToken ct)
    {
        var id  = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
        _pending[id] = tcs;
        try
        {
            var msg = JsonRpcMessage.Request(JsonRpcCodec.ToElement(id), method, @params);
            await _transport.SendAsync(msg, ct);
            return await tcs.Task.WaitAsync(ct);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>Sends a notification (no response expected).</summary>
    public ValueTask NotifyAsync(string method, JsonElement? @params, CancellationToken ct) =>
        _transport.SendAsync(JsonRpcMessage.Notification(method, @params), ct);

    /// <summary>Sends a response for a previously-received request.</summary>
    public ValueTask SendResponseAsync(JsonElement id, JsonElement result, CancellationToken ct) =>
        _transport.SendAsync(JsonRpcMessage.Success(id, result), ct);

    /// <summary>Sends an error response for a previously-received request.</summary>
    public ValueTask SendErrorAsync(JsonElement id, JsonRpcError error, CancellationToken ct) =>
        _transport.SendAsync(JsonRpcMessage.Failure(id, error), ct);

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var msg in _transport.ReadAllAsync(ct))
            {
                if (msg.IsResponse)
                {
                    if (msg.Id is not { } idElement) continue;
                    if (!idElement.TryGetInt64(out var id)) continue;
                    if (!_pending.TryRemove(id, out var tcs)) continue;

                    if (msg.Error is { } err)
                        tcs.TrySetException(new McpException(err.Code, err.Message, err.Data));
                    else if (msg.Result is { } result)
                        tcs.TrySetResult(result);
                    else
                        tcs.TrySetResult(default);
                }
                else
                {
                    await _inbound.Writer.WriteAsync(msg, ct);
                }
            }
        }
        catch (OperationCanceledException) { /* expected on shutdown */ }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[MCP] Peer read loop failed on transport {TransportId}", _transport.Id);
        }
        finally
        {
            _inbound.Writer.TryComplete();
            foreach (var (_, tcs) in _pending)
                tcs.TrySetException(new McpException(JsonRpcErrorCodes.InternalError, "Transport closed"));
            _pending.Clear();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        if (_readLoop is not null)
        {
            try { await _readLoop; } catch { /* swallow */ }
        }
        _cts?.Dispose();
    }
}
