using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GECO.Omni.Mcp.Abstractions;
using GECO.Omni.Mcp.Core;
using GECO.Omni.Mcp.Core.Server;
using GECO.Omni.Mcp.Server.Security;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Mcp.Server;

/// <summary>
/// MCP server engine. Owns the read loop, handles built-in methods
/// (<c>initialize</c>, <c>tools/list</c>, <c>tools/call</c>) and applies
/// policy/audit middleware around each tool invocation. Transport-agnostic.
/// </summary>
public sealed class McpServerRuntime : IAsyncDisposable
{
    private readonly TimeProvider _time;

    private readonly IMcpTransport _transport;
    private readonly McpPeer _peer;
    private readonly McpInitializeHandshake _handshake;
    private readonly ToolDispatcher _dispatcher;
    private readonly ResourceDispatcher _resources;
    private readonly IPolicyGate _policy;
    private readonly IAuditSink _audit;
    private readonly SecretScrubber _scrubber;
    private readonly ILogger<McpServerRuntime> _logger;
    private readonly MutableMcpServerSession _session;

    private CancellationTokenSource? _cts;
    private Task? _runLoop;

    public McpServerRuntime(
        IMcpTransport transport,
        IEnumerable<IMcpServerTool> tools,
        McpServerOptions options,
        IPolicyGate policy,
        IAuditSink audit,
        ILogger<McpServerRuntime> logger,
        SecretScrubber? scrubber = null,
        IEnumerable<IMcpServerResourceProvider>? resourceProviders = null, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _transport  = transport;
        _peer       = new McpPeer(transport, logger);
        _dispatcher = new ToolDispatcher(tools);
        _resources  = new ResourceDispatcher(resourceProviders ?? []);
        _policy     = policy;
        _audit      = audit;
        _logger     = logger;
        _scrubber   = scrubber ?? new SecretScrubber();
        _session    = new MutableMcpServerSession();
        // con almeno una fonte di risorse il server dichiara la capability, se l'host non l'ha già fatto
        var capabilities = _resources.Any && options.Capabilities.Resources is null
            ? options.Capabilities with { Resources = new McpFeatureCapability(false) }
            : options.Capabilities;
        _handshake  = new McpInitializeHandshake(
            options.ToServerInfo(),
            capabilities,
            options.InstructionsProvider,
            options.SessionInstructionsProvider);
    }

    public async Task StartAsync(CancellationToken ct)
    {
        await _transport.StartAsync(ct);
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _peer.Start(_cts.Token);
        _runLoop = Task.Run(() => RunAsync(_cts.Token), _cts.Token);
        _logger.LogInformation("[MCP/server] Started with {ToolCount} tool(s) on transport {TransportId}",
            _dispatcher.Count, _transport.Id);
    }

    public async Task StopAsync(CancellationToken ct)
    {
        _cts?.Cancel();
        if (_runLoop is not null)
        {
            try { await _runLoop.WaitAsync(ct); } catch { /* swallow */ }
        }
        await _transport.StopAsync(ct);
    }

    private async Task RunAsync(CancellationToken ct)
    {
        await foreach (var msg in _peer.ReadRequestsAsync(ct))
        {
            if (msg.IsNotification)
            {
                // Notifications are accepted but currently ignored beyond logging.
                _logger.LogDebug("[MCP/server] Notification received: {Method}", msg.Method);
                continue;
            }
            if (!msg.IsRequest) continue;

            _ = Task.Run(() => HandleRequestAsync(msg, ct), ct);
        }
    }

    private async Task HandleRequestAsync(JsonRpcMessage msg, CancellationToken ct)
    {
        var id = msg.Id!.Value;
        try
        {
            JsonElement result = msg.Method switch
            {
                "initialize"            => JsonRpcCodec.ToElement(_handshake.Handle(msg.Params ?? default, _session)),
                "tools/list"            => _dispatcher.BuildListResponse(),
                "tools/call"            => await DispatchToolCallAsync(msg.Params ?? default, ct),
                "resources/list"        => await _resources.BuildListResponseAsync(_session, ct),
                "resources/read"        => await _resources.ReadAsync(msg.Params ?? default, _session, ct),
                "ping"                  => JsonRpcCodec.ToElement(new { }),
                _                        => throw McpException.MethodNotFound(msg.Method!),
            };
            await _peer.SendResponseAsync(id, result, ct);
        }
        catch (McpException ex)
        {
            await _peer.SendErrorAsync(id, ex.ToError(), ct);
        }
        catch (PolicyDeniedException ex)
        {
            await _peer.SendErrorAsync(id,
                new JsonRpcError(JsonRpcErrorCodes.PolicyDenied, ex.Reason, JsonRpcCodec.ToElement(new { tool = ex.ToolName })), ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[MCP/server] Request handler failed: {Method}", msg.Method);
            await _peer.SendErrorAsync(id,
                new JsonRpcError(JsonRpcErrorCodes.InternalError, ex.Message, null), ct);
        }
    }

    private async ValueTask<JsonElement> DispatchToolCallAsync(JsonElement @params, CancellationToken ct)
    {
        // Resolve tool name for audit even if dispatch fails.
        string toolName = @params.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
            ? n.GetString()! : "<unknown>";
        var args = @params.TryGetProperty("arguments", out var a) ? a : JsonRpcCodec.ToElement(new { });
        var argsScrubbed = _scrubber.Scrub(args);
        var argsHash     = HashArgs(args);
        var correlationId = Guid.NewGuid().ToString("N");

        var sw = Stopwatch.StartNew();
        try
        {
            var result = await _dispatcher.CallAsync(@params, _session, ct);
            sw.Stop();
            await _audit.WriteAsync(new ToolInvocationAudit(
                Timestamp: _time.GetUtcNow(),
                CorrelationId: correlationId,
                PrincipalId: _session.Principal?.Id,
                ToolName: toolName,
                Family: null,
                Outcome: "ok",
                DurationMs: sw.ElapsedMilliseconds,
                ArgumentsScrubbed: argsScrubbed,
                ArgumentsHash: argsHash,
                ErrorMessage: null,
                ErrorClass: null), ct);
            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            await _audit.WriteAsync(new ToolInvocationAudit(
                Timestamp: _time.GetUtcNow(),
                CorrelationId: correlationId,
                PrincipalId: _session.Principal?.Id,
                ToolName: toolName,
                Family: null,
                Outcome: ex is PolicyDeniedException ? "denied" : "error",
                DurationMs: sw.ElapsedMilliseconds,
                ArgumentsScrubbed: argsScrubbed,
                ArgumentsHash: argsHash,
                ErrorMessage: ex.Message,
                ErrorClass: ex.GetType().FullName), ct);
            throw;
        }
    }

    private static string HashArgs(JsonElement args)
    {
        var bytes = Encoding.UTF8.GetBytes(args.GetRawText());
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None);
        await _peer.DisposeAsync();
        await _transport.DisposeAsync();
        _cts?.Dispose();
    }
}
