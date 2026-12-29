using System.Diagnostics;
using System.Runtime.InteropServices;
using GECO.Omni.Mcp.Abstractions;
using GECO.Omni.Mcp.Core;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Mcp.Transport.Stdio;

/// <summary>
/// Stdio transport for a client that spawns a server process and pipes its stdio.
/// On Windows, the child is attached to a Job Object with
/// <c>JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE</c> so the entire subtree is killed
/// atomically when the client exits or the transport is disposed.
/// </summary>
public sealed class StdioClientTransport : IMcpTransport
{
    private readonly StdioClientOptions _options;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private Process? _process;
    private WindowsJobObject? _job;

    public string Id { get; }
    public McpTransportState State { get; private set; } = McpTransportState.Created;
    public event Func<McpTransportState, ValueTask>? StateChanged;

    public StdioClientTransport(StdioClientOptions options, ILogger<StdioClientTransport> logger)
    {
        _options = options;
        _logger  = logger;
        Id       = $"stdio-client/{Path.GetFileName(options.Command)}";
    }

    public async ValueTask StartAsync(CancellationToken ct)
    {
        await TransitionAsync(McpTransportState.Starting);
        var psi = new ProcessStartInfo
        {
            FileName               = _options.Command,
            RedirectStandardInput  = true,
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            UseShellExecute        = false,
            CreateNoWindow         = true,
            WorkingDirectory       = _options.WorkingDirectory ?? Environment.CurrentDirectory,
        };
        foreach (var arg in _options.Arguments) psi.ArgumentList.Add(arg);
        foreach (var (k, v) in _options.Environment) psi.Environment[k] = v;

        _process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start MCP server: {_options.Command}");

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            try
            {
                _job = WindowsJobObject.Create();
                _job.Assign(_process);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[MCP/stdio-client] Job Object setup failed; falling back to entireProcessTree kill");
                _job?.Dispose();
                _job = null;
            }
        }

        // Forward stderr to logger so the spawning app can observe server logs.
        _ = Task.Run(async () =>
        {
            try
            {
                string? line;
                while ((line = await _process.StandardError.ReadLineAsync()) is not null)
                    _logger.LogInformation("[MCP/server-stderr] {Line}", line);
            }
            catch { /* process exited */ }
        }, CancellationToken.None);

        await TransitionAsync(McpTransportState.Ready);
        _logger.LogInformation("[MCP/stdio-client] Server started: {Command} (PID {Pid})", _options.Command, _process.Id);
    }

    public async ValueTask StopAsync(CancellationToken ct)
    {
        await TransitionAsync(McpTransportState.Stopped);
        if (_process is { HasExited: false })
        {
            try
            {
                _process.StandardInput.Close();
                if (!_process.WaitForExit(2_000))
                    _process.Kill(entireProcessTree: true);
            }
            catch { /* best-effort */ }
        }
    }

    public async ValueTask SendAsync(JsonRpcMessage message, CancellationToken ct)
    {
        if (_process is null) throw new InvalidOperationException("Transport not started");
        var json = JsonRpcCodec.Serialize(message);
        await _writeLock.WaitAsync(ct);
        try
        {
            await _process.StandardInput.WriteLineAsync(json.AsMemory(), ct);
            await _process.StandardInput.FlushAsync(ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async IAsyncEnumerable<JsonRpcMessage> ReadAllAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        if (_process is null) throw new InvalidOperationException("Transport not started");
        var reader = _process.StandardOutput;
        while (!ct.IsCancellationRequested)
        {
            string? line;
            try { line = await reader.ReadLineAsync(ct); }
            catch (OperationCanceledException) { yield break; }
            if (line is null) yield break;
            if (string.IsNullOrWhiteSpace(line)) continue;

            JsonRpcMessage? msg = null;
            try { msg = JsonRpcCodec.Deserialize(line); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[MCP/stdio-client] Malformed JSON-RPC line dropped");
            }
            if (msg is not null) yield return msg;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None);
        if (_job is not null && RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            _job.Dispose();
        _process?.Dispose();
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

public sealed class StdioClientOptions
{
    public required string Command { get; init; }
    public IReadOnlyList<string> Arguments { get; init; } = [];
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();
    public string? WorkingDirectory { get; init; }
}
