using System.Text.Json;
using GECO.Omni.Providers.Anthropic.Cli;

namespace GECO.Omni.Workforce.Runtime.ClaudeCode;

/// <summary>
/// Traduce gli eventi <c>stream-json</c> del CLI (forma verificata con il CLI 2.1.325) negli eventi neutri di
/// <see cref="IAgentRuntime"/>. Un evento che il traduttore non conosce non produce nulla: il CLI aggiunge tipi nel tempo
/// e un tipo nuovo non deve rompere un turno.
/// </summary>
internal static class ClaudeCodeStreamTranslator
{
    private const int SummaryMaxChars = 300;

    public static IEnumerable<AgentRunEvent> Translate(ClaudeStreamEvent ev)
    {
        ArgumentNullException.ThrowIfNull(ev);
        var raw = ev.Raw;
        var hasRaw = raw.ValueKind == JsonValueKind.Object;

        switch (ev.Type)
        {
            case "system" when ev.Subtype == "init" && hasRaw:
                yield return new AgentSessionStarted(
                    Str(raw, "session_id"),
                    Str(raw, "model"),
                    Strings(raw, "tools"),
                    McpServerNames(raw));
                break;

            case "assistant" when hasRaw:
                foreach (var e in AssistantBlocks(raw))
                    yield return e;
                if (raw.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object
                    && message.TryGetProperty("usage", out var messageUsage) && messageUsage.ValueKind == JsonValueKind.Object)
                {
                    yield return new AgentUsageObserved(Str(message, "id"),
                        new TokenUsage(Long(messageUsage, "input_tokens"), Long(messageUsage, "output_tokens"), Long(messageUsage, "cache_read_input_tokens"), Long(messageUsage, "cache_creation_input_tokens")));
                }
                break;

            case "user" when hasRaw:
                foreach (var e in ToolResults(raw))
                    yield return e;
                break;

            case "rate_limit_event" when hasRaw:
                if (PlanWindows(raw) is { Count: > 0 } windows)
                    yield return new PlanUsageObserved(windows);
                break;

            case "result":
                yield return new AgentRunCompleted(Result(ev));
                break;
        }
    }

    /// <summary>L'esito di un evento <c>result</c>: dall'evento del CLI quando c'è, dalla risposta ricomposta quando il client l'ha sintetizzato (errore, timeout).</summary>
    internal static AgentRunResult Result(ClaudeStreamEvent ev)
    {
        var response = ev.Result;
        var raw = ev.Raw;
        if (raw.ValueKind != JsonValueKind.Object)
        {
            return new AgentRunResult
            {
                IsError = response?.IsError ?? true,
                Text = response?.Text ?? string.Empty,
                SessionId = response?.SessionId,
                Turns = response?.NumTurns ?? 0,
                Usage = new TokenUsage(response?.InputTokens ?? 0, response?.OutputTokens ?? 0, 0, 0),
                ErrorDetail = response?.ErrorDetail ?? (response is null ? "Il CLI non ha prodotto un risultato." : null),
            };
        }

        var usage = raw.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object
            ? new TokenUsage(Long(u, "input_tokens"), Long(u, "output_tokens"), Long(u, "cache_read_input_tokens"), Long(u, "cache_creation_input_tokens"))
            : TokenUsage.Zero;

        var denials = new List<DeniedToolCall>();
        if (raw.TryGetProperty("permission_denials", out var pd) && pd.ValueKind == JsonValueKind.Array)
            foreach (var d in pd.EnumerateArray())
                denials.Add(new DeniedToolCall(Str(d, "tool_use_id") ?? string.Empty, Str(d, "tool_name") ?? string.Empty));

        var isError = response?.IsError ?? (raw.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True);
        return new AgentRunResult
        {
            IsError = isError,
            Text = response?.Text ?? Str(raw, "result") ?? string.Empty,
            SessionId = Str(raw, "session_id"),
            Turns = (int)Long(raw, "num_turns"),
            Usage = usage,
            Denials = denials,
            ErrorDetail = isError ? response?.ErrorDetail ?? Str(raw, "subtype") : null,
            Duration = TimeSpan.FromMilliseconds(Long(raw, "duration_ms")),
        };
    }

    private static IEnumerable<AgentRunEvent> AssistantBlocks(JsonElement raw)
    {
        if (!raw.TryGetProperty("message", out var msg) || !msg.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            yield break;
        foreach (var block in content.EnumerateArray())
        {
            switch (Str(block, "type"))
            {
                case "text" when Str(block, "text") is { Length: > 0 } text:
                    yield return new AgentTextProduced(text);
                    break;
                case "tool_use":
                    yield return new AgentToolCallRequested(
                        Str(block, "id") ?? string.Empty,
                        Str(block, "name") ?? string.Empty,
                        block.TryGetProperty("input", out var input) ? input.Clone() : default);
                    break;
            }
        }
    }

    private static IEnumerable<AgentRunEvent> ToolResults(JsonElement raw)
    {
        if (!raw.TryGetProperty("message", out var msg) || !msg.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            yield break;
        foreach (var block in content.EnumerateArray())
        {
            if (Str(block, "type") != "tool_result")
                continue;
            var isError = block.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True;
            yield return new AgentToolCallCompleted(Str(block, "tool_use_id") ?? string.Empty, isError, Summary(block));
        }
    }

    private static string Summary(JsonElement block)
    {
        if (!block.TryGetProperty("content", out var c))
            return string.Empty;
        var text = c.ValueKind switch
        {
            JsonValueKind.String => c.GetString() ?? string.Empty,
            JsonValueKind.Array => string.Concat(c.EnumerateArray().Select(x => Str(x, "text") ?? string.Empty)),
            _ => c.GetRawText(),
        };
        return text.Length <= SummaryMaxChars ? text : text[..SummaryMaxChars] + "…";
    }

    private static List<PlanUsageWindow> PlanWindows(JsonElement raw)
    {
        var list = new List<PlanUsageWindow>();
        if (!raw.TryGetProperty("rate_limit_info", out var info) || info.ValueKind != JsonValueKind.Object)
            return list;
        if (info.TryGetProperty("unifiedWindows", out var windows) && windows.ValueKind == JsonValueKind.Object)
        {
            foreach (var w in windows.EnumerateObject())
            {
                if (w.Value.ValueKind != JsonValueKind.Object)
                    continue;
                list.Add(new PlanUsageWindow(w.Name, Double(w.Value, "utilization"), UnixTime(w.Value, "resetsAt"), Str(w.Value, "status")));
            }
        }
        else if (Str(info, "rateLimitType") is { } type)
        {
            // Forma senza finestre unificate: una sola finestra, senza quota.
            list.Add(new PlanUsageWindow(type, double.NaN, UnixTime(info, "resetsAt"), Str(info, "status")));
        }

        return list;
    }

    private static List<string> McpServerNames(JsonElement raw)
    {
        var names = new List<string>();
        if (raw.TryGetProperty("mcp_servers", out var servers) && servers.ValueKind == JsonValueKind.Array)
            foreach (var s in servers.EnumerateArray())
                if (Str(s, "name") is { } name)
                    names.Add(name);
        return names;
    }

    private static List<string> Strings(JsonElement e, string name)
    {
        var list = new List<string>();
        if (e.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var x in arr.EnumerateArray())
                if (x.ValueKind == JsonValueKind.String && x.GetString() is { } s)
                    list.Add(s);
        return list;
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Long(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    private static double Double(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;

    private static DateTimeOffset? UnixTime(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var s)
            ? DateTimeOffset.FromUnixTimeSeconds(s)
            : null;
}
