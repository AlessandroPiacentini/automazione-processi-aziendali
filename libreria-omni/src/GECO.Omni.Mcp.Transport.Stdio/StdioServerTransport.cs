using System.Threading.Channels;
using GECO.Omni.Mcp.Abstractions;
using GECO.Omni.Mcp.Core;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Mcp.Transport.Stdio;

/// <summary>
/// Stdio transport for a server process: reads JSON-RPC lines from <c>Console.In</c>
/// and writes responses/notifications to <c>Console.Out</c>. Suitable for being
/// spawned by an MCP client. Application logs MUST go to <c>Console.Error</c> only —
/// stdout is reserved for the protocol.
/// </summary>
public sealed class StdioServerTransport : IMcpTransport
{
    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ILogger _logger;

    public string Id => "stdio-server";
    public McpTransportState State { get; private set; } = McpTransportState.Created;
    public event Func<McpTransportState, ValueTask>? StateChanged;

    public StdioServerTransport(ILogger<StdioServerTransport> logger, TextReader? input = null, TextWriter? output = null)
    {
        _logger = logger;
        _input  = input  ?? Console.In;
        _output = output ?? Console.Out;
    }

    public async ValueTask StartAsync(CancellationToken ct)
    {
        await TransitionAsync(McpTransportState.Starting);
        await TransitionAsync(McpTransportState.Ready);
    }

    public async ValueTask StopAsync(CancellationToken ct)
    {
        await TransitionAsync(McpTransportState.Stopped);
    }

    public async ValueTask SendAsync(JsonRpcMessage message, CancellationToken ct)
    {
        var json = JsonRpcCodec.Serialize(message);
        await _writeLock.WaitAsync(ct);
        try
        {
            await _output.WriteLineAsync(json.AsMemory(), ct);
            await _output.FlushAsync(ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async IAsyncEnumerable<JsonRpcMessage> ReadAllAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            string? line;
            try
            {
                line = await _input.ReadLineAsync(ct);
            }
            catch (OperationCanceledException) { yield break; }
            if (line is null) yield break;
            if (string.IsNullOrWhiteSpace(line)) continue;

            JsonRpcMessage? msg = null;
            try { msg = JsonRpcCodec.Deserialize(line); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[MCP/stdio] Malformed JSON-RPC line dropped");
            }
            if (msg is not null) yield return msg;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None);
        _writeLock.Dispose();
    }

    private async ValueTask TransitionAsync(McpTransportState next)
    {
        State = next;
        var handler = StateChanged;
        if (handler is null) return;
        foreach (var sub in handler.GetInvocationList().Cast<Func<McpTransportState, ValueTask>>())
        {
            try { await sub(next); } catch { /* swallow */ }
        }
    }
}
