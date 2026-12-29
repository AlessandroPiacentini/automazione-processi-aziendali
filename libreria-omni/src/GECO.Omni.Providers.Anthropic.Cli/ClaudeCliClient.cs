using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Providers.Anthropic.Cli;

/// <summary>
/// Spawns <c>claude</c> subprocesses in headless mode (<c>--print --output-format json</c>)
/// and resumes past sessions (<c>--resume &lt;id&gt;</c>) to keep the CLAUDE.md cache warm
/// and preserve conversational state across voice turns. Per-call options cover the
/// "pure generation" use too: a JSON schema, a replaced system prompt, no tools, no session.
/// </summary>
public sealed class ClaudeCliClient : IClaudeCliClient
{
    private readonly ClaudeCliSettings _settings;
    private readonly ILogger<ClaudeCliClient>? _logger;
    private readonly ConcurrentDictionary<string, string> _sessionIdsByCwd = new(StringComparer.OrdinalIgnoreCase);

    public ClaudeCliClient(
        ClaudeCliSettings settings,
        ILogger<ClaudeCliClient>? logger = null)
    {
        _settings = settings;
        _logger = logger;
    }

    public Task<ClaudeResponse> AskAsync(string prompt, CancellationToken ct = default)
        => AskInAsync(DefaultCwd, prompt, null, ct);

    public Task<ClaudeResponse> AskInAsync(string cwd, string prompt, CancellationToken ct = default)
        => AskInAsync(cwd, prompt, null, ct);

    public Task<ClaudeResponse> AskAsync(string prompt, ClaudeCliCallOptions? options, CancellationToken ct = default)
        => AskInAsync(DefaultCwd, prompt, options, ct);

    public async Task<ClaudeResponse> AskInAsync(string cwd, string prompt, ClaudeCliCallOptions? options, CancellationToken ct = default)
    {
        using var call = Prepare(cwd, prompt, options);
        var args = ClaudeCliArgBuilder.Build(call.Settings, call.ResumeId);

        using var process = CreateProcess(call, args);
        var stdoutSb = new StringBuilder();
        var stderrSb = new StringBuilder();

        process.OutputDataReceived += (_, e) => { if (e.Data is not null) stdoutSb.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderrSb.AppendLine(e.Data); };

        if (TryStart(process, call.Settings) is { } startError) return startError;

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await WritePromptAsync(process, prompt, ct);

        var timeout = TimeSpan.FromSeconds(Math.Max(5, call.Settings.TimeoutSeconds));
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            return Abort(process, ct, timeout);
        }

        var stdout = stdoutSb.ToString();
        var stderr = stderrSb.ToString();

        if (process.ExitCode != 0)
            return ExitError(process.ExitCode, stderr, stdout, call);

        return ParseResponse(stdout, stderr, call);
    }

    public IAsyncEnumerable<ClaudeStreamEvent> StreamAsync(string? cwd, string prompt, ClaudeCliCallOptions? options = null, CancellationToken ct = default)
        => StreamCore(cwd ?? DefaultCwd, prompt, options, ct);

    private async IAsyncEnumerable<ClaudeStreamEvent> StreamCore(
        string cwd, string prompt, ClaudeCliCallOptions? options, [EnumeratorCancellation] CancellationToken ct)
    {
        using var call = Prepare(cwd, prompt, options);
        var args = ClaudeCliArgBuilder.BuildStreaming(call.Settings, call.ResumeId, options?.IncludePartialMessages == true);

        using var process = CreateProcess(call, args);
        var stderrSb = new StringBuilder();
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderrSb.AppendLine(e.Data); };

        if (TryStart(process, call.Settings) is { } startError)
        {
            yield return Final(startError);
            yield break;
        }
        process.BeginErrorReadLine();
        await WritePromptAsync(process, prompt, ct);

        var timeout = TimeSpan.FromSeconds(Math.Max(5, call.Settings.TimeoutSeconds));
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        ClaudeResponse? final = null;
        bool aborted = false;
        while (true)
        {
            string? line;
            try
            {
                line = await process.StandardOutput.ReadLineAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                final = Abort(process, ct, timeout);
                aborted = true;
                break;
            }
            if (line is null) break;
            if (string.IsNullOrWhiteSpace(line)) continue;

            var ev = ParseStreamLine(line, call);
            if (ev is null) continue;
            if (ev.Result is not null) final = ev.Result;
            yield return ev;
        }

        if (aborted)
        {
            // Annullata o scaduta: l'evento finale non è arrivato dal CLI, lo si sintetizza qui.
            yield return Final(final!);
            yield break;
        }

        try { await process.WaitForExitAsync(CancellationToken.None); } catch { /* già terminato */ }
        if (final is null)
        {
            // Il CLI è uscito senza un evento result: lo si ricompone da exit code e stderr.
            var stderr = stderrSb.ToString();
            yield return Final(process.ExitCode != 0
                ? ExitError(process.ExitCode, stderr, null, call)
                : new ClaudeResponse { Text = string.Empty, IsError = true, ErrorDetail = string.IsNullOrWhiteSpace(stderr) ? "No result event." : stderr.Trim() });
        }
    }

    public void ResetSession(string? cwd = null)
    {
        if (cwd is null)
            _sessionIdsByCwd.Clear();
        else
            _sessionIdsByCwd.TryRemove(Path.GetFullPath(cwd).TrimEnd(Path.DirectorySeparatorChar), out _);
    }

    private string DefaultCwd =>
        !string.IsNullOrWhiteSpace(_settings.WorkspaceRoot) ? _settings.WorkspaceRoot : Environment.CurrentDirectory;

    /// <summary>
    /// Everything a call needs before spawning: effective settings (configured + per-call options),
    /// the normalised cwd, the session to resume, and the temporary files holding long system
    /// prompts — deleted when the call is disposed.
    /// </summary>
    private sealed class PreparedCall(ClaudeCliSettings settings, string cwd, string? resumeId, List<string> tempFiles) : IDisposable
    {
        public ClaudeCliSettings Settings { get; } = settings;
        public string Cwd { get; } = cwd;
        public string? ResumeId { get; } = resumeId;

        public void Dispose()
        {
            foreach (var f in tempFiles)
                try { File.Delete(f); } catch { /* best effort */ }
        }
    }

    private PreparedCall Prepare(string cwd, string prompt, ClaudeCliCallOptions? options)
    {
        if (string.IsNullOrWhiteSpace(prompt))
            throw new ArgumentException("Prompt cannot be empty.", nameof(prompt));
        if (!Directory.Exists(cwd))
            throw new DirectoryNotFoundException($"Claude cwd does not exist: {cwd}");

        var normalizedCwd = Path.GetFullPath(cwd).TrimEnd(Path.DirectorySeparatorChar);
        var effective = options?.ApplyTo(_settings) ?? _settings;
        var resumeId = effective.PersistSession && _sessionIdsByCwd.TryGetValue(normalizedCwd, out var known) ? known : null;

        if (!string.IsNullOrWhiteSpace(effective.McpConfigPath) && !File.Exists(effective.McpConfigPath))
        {
            _logger?.LogWarning("mcp-config path does not exist, skipping: {Path}", effective.McpConfigPath);
            effective = effective with { McpConfigPath = null };
        }

        // Un prompt di sistema lungo sulla riga di comando sfiora il limite di CreateProcessW
        // (32.767 caratteri): oltre la soglia lo si passa con un file temporaneo.
        var temp = new List<string>();
        int max = Math.Max(0, effective.InlineSystemPromptMaxChars);
        if (effective.SystemPrompt is { } sp && sp.Length > max)
            effective = effective with { SystemPrompt = null, SystemPromptFile = WriteTemp(sp, temp) };
        if (effective.AppendSystemPrompt is { } ap && ap.Length > max)
            effective = effective with { AppendSystemPrompt = null, AppendSystemPromptFile = WriteTemp(ap, temp) };

        return new PreparedCall(effective, normalizedCwd, resumeId, temp);
    }

    private static string WriteTemp(string text, List<string> temp)
    {
        var dir = Path.Combine(Path.GetTempPath(), "geco-omni-claude-cli");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        temp.Add(path);
        return path;
    }

    private Process CreateProcess(PreparedCall call, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = call.Settings.ClaudePath,
            WorkingDirectory = call.Cwd,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        var bashPath = call.Settings.GitBashPath ?? AutoDetectGitBashPath();
        if (!string.IsNullOrWhiteSpace(bashPath) && File.Exists(bashPath))
            psi.Environment["CLAUDE_CODE_GIT_BASH_PATH"] = bashPath;

        // Prompt is always sent via stdin to avoid Win32 cmdline length limit (~32K chars).
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        _logger?.LogDebug("Spawning claude CLI — cwd={Cwd} resume={Resume} persist={Persist} args={Args}",
            call.Cwd, call.ResumeId ?? "(new)", call.Settings.PersistSession, string.Join(' ', psi.ArgumentList));

        return new Process { StartInfo = psi };
    }

    private ClaudeResponse? TryStart(Process process, ClaudeCliSettings settings)
    {
        try
        {
            process.Start();
            return null;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex,
                "Failed to start Claude CLI '{Path}'. Ensure it's installed and in PATH.", settings.ClaudePath);
            return new ClaudeResponse
            {
                Text = string.Empty,
                IsError = true,
                ErrorDetail = $"Cannot launch '{settings.ClaudePath}': {ex.Message}",
            };
        }
    }

    private async Task WritePromptAsync(Process process, string prompt, CancellationToken ct)
    {
        try
        {
            await process.StandardInput.WriteAsync(prompt.AsMemory(), ct);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to write prompt to claude stdin.");
        }
        finally
        {
            process.StandardInput.Close();
        }
    }

    private ClaudeResponse Abort(Process process, CancellationToken callerCt, TimeSpan timeout)
    {
        try { process.Kill(entireProcessTree: true); } catch { /* best effort */ }
        var reason = callerCt.IsCancellationRequested ? "cancelled by caller" : $"timed out after {timeout.TotalSeconds:F0}s";
        _logger?.LogWarning("Claude CLI {Reason}.", reason);
        return new ClaudeResponse { Text = string.Empty, IsError = true, ErrorDetail = reason };
    }

    private ClaudeResponse ExitError(int exitCode, string stderr, string? stdout, PreparedCall call)
    {
        // Con --max-budget-usd o --json-schema il CLI può uscire con codice ≠ 0 pur avendo scritto un
        // result (is_error + motivo): quello dice più di stderr, e lo si restituisce.
        if (!string.IsNullOrWhiteSpace(stdout))
        {
            var parsed = ParseResponse(stdout, stderr, call);
            if (parsed.ErrorDetail is null || !parsed.ErrorDetail.StartsWith("JSON parse error", StringComparison.Ordinal))
                return parsed with { IsError = true, ErrorDetail = parsed.ErrorDetail ?? $"Exit code {exitCode}" };
        }

        _logger?.LogError("Claude CLI exited with code {Code}. stderr: {Stderr}", exitCode, stderr.Trim());
        return new ClaudeResponse
        {
            Text = string.Empty,
            IsError = true,
            ErrorDetail = string.IsNullOrWhiteSpace(stderr) ? $"Exit code {exitCode}" : stderr.Trim(),
        };
    }

    private ClaudeResponse ParseResponse(string stdout, string stderr, PreparedCall call)
    {
        if (string.IsNullOrWhiteSpace(stdout))
        {
            return new ClaudeResponse
            {
                Text = string.Empty,
                IsError = true,
                ErrorDetail = string.IsNullOrWhiteSpace(stderr) ? "Empty stdout." : stderr.Trim(),
            };
        }

        try
        {
            using var doc = JsonDocument.Parse(stdout);
            return FromResult(doc.RootElement, call);
        }
        catch (JsonException ex)
        {
            _logger?.LogError(ex, "Failed to parse Claude CLI JSON output. Raw: {Raw}",
                stdout.Length > 500 ? stdout[..500] + "…" : stdout);
            return new ClaudeResponse
            {
                Text = string.Empty,
                IsError = true,
                ErrorDetail = $"JSON parse error: {ex.Message}",
            };
        }
    }

    /// <summary>Builds the response from a CLI <c>result</c> object — the same in json and stream-json.</summary>
    private ClaudeResponse FromResult(JsonElement root, PreparedCall call)
    {
        var text = root.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.String ? (r.GetString() ?? string.Empty) : string.Empty;
        var sessionId = root.TryGetProperty("session_id", out var s) ? s.GetString() : null;
        var numTurns = root.TryGetProperty("num_turns", out var nt) && nt.ValueKind == JsonValueKind.Number
            ? nt.GetInt32() : 0;
        var cost = root.TryGetProperty("total_cost_usd", out var c) && c.ValueKind == JsonValueKind.Number
            ? c.GetDouble() : (double?)null;
        int? inTok = null, outTok = null;
        if (root.TryGetProperty("usage", out var usage))
        {
            if (usage.TryGetProperty("input_tokens", out var it) && it.ValueKind == JsonValueKind.Number)
                inTok = it.GetInt32();
            if (usage.TryGetProperty("output_tokens", out var ot) && ot.ValueKind == JsonValueKind.Number)
                outTok = ot.GetInt32();
        }
        var isError = root.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True;
        JsonElement? structured = root.TryGetProperty("structured_output", out var so) && so.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            ? so.Clone() : null;
        string? errorDetail = null;
        if (isError)
        {
            var subtype = root.TryGetProperty("subtype", out var st) ? st.GetString() : null;
            errorDetail = string.IsNullOrEmpty(text) ? subtype ?? "CLI reported an error." : text;
        }

        // Solo una sessione persistita si può riprendere: con --no-session-persistence l'id non va ricordato.
        if (call.Settings.PersistSession && !string.IsNullOrWhiteSpace(sessionId))
            _sessionIdsByCwd[call.Cwd] = sessionId!;

        _logger?.LogInformation(
            "Claude CLI done — turns={Turns} cost=${Cost} in={In} out={Out} session={Sid} structured={Structured}",
            numTurns, cost, inTok, outTok, sessionId, structured is not null);

        return new ClaudeResponse
        {
            Text = text,
            SessionId = sessionId,
            NumTurns = numTurns,
            CostUsd = cost,
            InputTokens = inTok,
            OutputTokens = outTok,
            IsError = isError,
            ErrorDetail = errorDetail,
            StructuredOutput = structured,
        };
    }

    private ClaudeStreamEvent? ParseStreamLine(string line, PreparedCall call)
    {
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(line);
            root = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            _logger?.LogDebug("Ignoring non-JSON stream line: {Line}", line.Length > 200 ? line[..200] + "…" : line);
            return null;
        }

        var type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "unknown" : "unknown";
        var subtype = root.TryGetProperty("subtype", out var st) ? st.GetString() : null;
        string? text = type switch
        {
            "assistant" => AssistantText(root),
            "stream_event" => DeltaText(root),
            _ => null,
        };
        var result = type == "result" ? FromResult(root, call) : null;
        return new ClaudeStreamEvent { Type = type, Subtype = subtype, Text = text, Raw = root, Result = result };
    }

    private static string? AssistantText(JsonElement root)
    {
        if (!root.TryGetProperty("message", out var msg) || !msg.TryGetProperty("content", out var content)
            || content.ValueKind != JsonValueKind.Array)
            return null;
        var sb = new StringBuilder();
        foreach (var block in content.EnumerateArray())
            if (block.TryGetProperty("type", out var bt) && bt.GetString() == "text" && block.TryGetProperty("text", out var tx))
                sb.Append(tx.GetString());
        return sb.Length == 0 ? null : sb.ToString();
    }

    private static string? DeltaText(JsonElement root)
    {
        if (root.TryGetProperty("event", out var ev) && ev.TryGetProperty("delta", out var delta)
            && delta.TryGetProperty("type", out var dt) && dt.GetString() == "text_delta"
            && delta.TryGetProperty("text", out var tx))
            return tx.GetString();
        return null;
    }

    private static ClaudeStreamEvent Final(ClaudeResponse response) =>
        new() { Type = "result", Subtype = response.IsError ? "error" : "success", Text = null, Result = response };

    private static string? AutoDetectGitBashPath()
    {
        if (!OperatingSystem.IsWindows()) return null;

        ReadOnlySpan<string> candidates =
        [
            @"C:\Program Files\Git\bin\bash.exe",
            @"C:\Program Files (x86)\Git\bin\bash.exe",
            @"D:\Program Files\Git\bin\bash.exe",
            @"D:\Program Files (x86)\Git\bin\bash.exe",
            @"C:\Program Files\Git\usr\bin\bash.exe",
            @"D:\Program Files\Git\usr\bin\bash.exe",
        ];
        foreach (var c in candidates)
            if (File.Exists(c)) return c;
        return null;
    }
}
