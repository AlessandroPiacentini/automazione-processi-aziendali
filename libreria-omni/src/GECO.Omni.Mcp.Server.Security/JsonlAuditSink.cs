using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Mcp.Server.Security;

/// <summary>
/// Appends one JSON line per audit event to a file. Append-only, lock-free
/// under serialized writes via internal semaphore. Suitable for single-process
/// MCP servers. Rotation is not implemented here — use logrotate or a host
/// service for size/date rotation.
/// </summary>
public sealed class JsonlAuditSink : IAuditSink, IDisposable
{
    private readonly string _path;
    private readonly ILogger<JsonlAuditSink> _logger;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly JsonSerializerOptions _options = new()
    {
        PropertyNamingPolicy   = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        WriteIndented          = false,
    };

    public JsonlAuditSink(string path, ILogger<JsonlAuditSink> logger)
    {
        _path   = path;
        _logger = logger;
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }

    public async ValueTask WriteAsync(ToolInvocationAudit evt, CancellationToken ct)
    {
        var line = JsonSerializer.Serialize(evt, _options);
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
            await using var writer = new StreamWriter(stream);
            await writer.WriteLineAsync(line.AsMemory(), ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[audit] Failed to append to {Path}", _path);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public void Dispose() => _writeLock.Dispose();
}
