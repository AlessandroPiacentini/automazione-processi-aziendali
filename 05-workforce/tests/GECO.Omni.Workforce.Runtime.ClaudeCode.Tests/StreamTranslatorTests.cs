using System.Text.Json;
using GECO.Omni.Providers.Anthropic.Cli;
using GECO.Omni.Workforce.Runtime.ClaudeCode;
using Xunit;

namespace GECO.Omni.Workforce.Runtime.ClaudeCode.Tests;

/// <summary>Eventi nella forma osservata con il CLI 2.1.325, ridotti ai campi che servono.</summary>
public sealed class StreamTranslatorTests
{
    internal static ClaudeStreamEvent Event(string json, ClaudeResponse? result = null)
    {
        var raw = JsonDocument.Parse(json).RootElement.Clone();
        return new ClaudeStreamEvent
        {
            Type = raw.GetProperty("type").GetString()!,
            Subtype = raw.TryGetProperty("subtype", out var s) ? s.GetString() : null,
            Raw = raw,
            Result = result,
        };
    }

    internal const string Init = """{"type":"system","subtype":"init","session_id":"63e8bf35-8b46-4a7b-935a-c938d129bf0b","model":"claude-haiku-5-5","tools":["Read","mcp__geco-bus__notify_user"],"mcp_servers":[{"name":"geco-bus","status":"connected"}],"permissionMode":"dontAsk","apiKeySource":"none"}""";
    internal const string Assistant = """{"type":"assistant","message":{"content":[{"type":"text","text":"Leggo il file."},{"type":"tool_use","id":"toolu_1","name":"Read","input":{"file_path":"a.txt"}}]}}""";
    internal const string ToolResult = """{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"toolu_1","is_error":true,"content":"PreToolUse:Read hook error: negata"}]}}""";
    internal const string RateLimit = """{"type":"rate_limit_event","rate_limit_info":{"status":"allowed","resetsAt":1794804000,"rateLimitType":"five_hour","unifiedWindows":{"five_hour":{"utilization":0.03,"resetsAt":1794804000,"status":"allowed"},"seven_day":{"utilization":0,"resetsAt":1795381200,"status":"allowed"}}}}""";
    internal const string Result = """{"type":"result","subtype":"success","is_error":false,"result":"pong","session_id":"63e8bf35-8b46-4a7b-935a-c938d129bf0b","num_turns":2,"duration_ms":1755,"usage":{"input_tokens":2,"cache_creation_input_tokens":3235,"cache_read_input_tokens":649,"output_tokens":4},"permission_denials":[{"tool_name":"Read","tool_use_id":"toolu_1","tool_input":{"file_path":"a.txt"}}]}""";

    [Fact]
    public void Un_messaggio_dell_assistente_porta_i_suoi_token_con_il_suo_id()
    {
        const string json = """{"type":"assistant","message":{"id":"msg_01","content":[{"type":"text","text":"ok"}],"usage":{"input_tokens":3,"output_tokens":7,"cache_read_input_tokens":1000,"cache_creation_input_tokens":50}}}""";

        var events = ClaudeCodeStreamTranslator.Translate(Event(json)).ToList();

        Assert.IsType<AgentTextProduced>(events[0]);
        var usage = Assert.IsType<AgentUsageObserved>(events[1]);
        Assert.Equal("msg_01", usage.MessageId);
        Assert.Equal(new TokenUsage(3, 7, 1000, 50), usage.Usage);
    }

    [Fact]
    public void Un_messaggio_senza_utilizzo_non_produce_l_evento()
    {
        Assert.DoesNotContain(ClaudeCodeStreamTranslator.Translate(Event(Assistant)), e => e is AgentUsageObserved);
    }

    [Fact]
    public void Init_diventa_la_configurazione_effettiva_della_sessione()
    {
        var e = Assert.IsType<AgentSessionStarted>(Assert.Single(ClaudeCodeStreamTranslator.Translate(Event(Init))));
        Assert.Equal("63e8bf35-8b46-4a7b-935a-c938d129bf0b", e.SessionId);
        Assert.Equal("claude-haiku-5-5", e.Model);
        Assert.Equal(["Read", "mcp__geco-bus__notify_user"], e.Tools);
        Assert.Equal(["geco-bus"], e.McpServers);
    }

    [Fact]
    public void Un_messaggio_dell_assistente_da_testo_e_richieste_di_tool_in_ordine()
    {
        var events = ClaudeCodeStreamTranslator.Translate(Event(Assistant)).ToList();
        Assert.Equal("Leggo il file.", Assert.IsType<AgentTextProduced>(events[0]).Text);
        var call = Assert.IsType<AgentToolCallRequested>(events[1]);
        Assert.Equal(("toolu_1", "Read"), (call.ToolUseId, call.ToolName));
        Assert.Equal("a.txt", call.Input.GetProperty("file_path").GetString());
    }

    [Fact]
    public void Un_tool_result_diventa_l_esito_della_chiamata()
    {
        var e = Assert.IsType<AgentToolCallCompleted>(Assert.Single(ClaudeCodeStreamTranslator.Translate(Event(ToolResult))));
        Assert.True(e.IsError);
        Assert.Contains("negata", e.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Il_rate_limit_event_da_le_finestre_del_piano()
    {
        var e = Assert.IsType<PlanUsageObserved>(Assert.Single(ClaudeCodeStreamTranslator.Translate(Event(RateLimit))));
        var five = Assert.Single(e.Windows, w => w.Window == "five_hour");
        Assert.Equal(0.03, five.Utilization, 5);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1794804000), five.ResetsAt);
        Assert.Contains(e.Windows, w => w.Window == "seven_day");
    }

    [Fact]
    public void Il_result_porta_tutti_i_token_le_negazioni_e_la_durata()
    {
        var response = new ClaudeResponse { Text = "pong", SessionId = "63e8bf35-8b46-4a7b-935a-c938d129bf0b", IsError = false };
        var r = Assert.IsType<AgentRunCompleted>(Assert.Single(ClaudeCodeStreamTranslator.Translate(Event(Result, response)))).Result;

        Assert.False(r.IsError);
        Assert.Equal("pong", r.Text);
        Assert.Equal(new TokenUsage(2, 4, 649, 3235), r.Usage);
        Assert.Equal(2, r.Turns);
        Assert.Equal(TimeSpan.FromMilliseconds(1755), r.Duration);
        Assert.Equal(new DeniedToolCall("toolu_1", "Read"), Assert.Single(r.Denials));
    }

    [Fact]
    public void Un_result_sintetizzato_dal_client_per_un_errore_e_un_esito_di_errore()
    {
        var synthetic = new ClaudeStreamEvent { Type = "result", Subtype = "error", Result = new ClaudeResponse { Text = string.Empty, IsError = true, ErrorDetail = "timed out after 60s" } };
        var r = Assert.IsType<AgentRunCompleted>(Assert.Single(ClaudeCodeStreamTranslator.Translate(synthetic))).Result;
        Assert.True(r.IsError);
        Assert.Equal("timed out after 60s", r.ErrorDetail);
    }

    [Theory]
    [InlineData("""{"type":"system","subtype":"hook_started","hook_id":"x"}""")]
    [InlineData("""{"type":"system","subtype":"thinking_tokens","estimated_tokens":50}""")]
    [InlineData("""{"type":"tipo_futuro","x":1}""")]
    [InlineData("""{"type":"assistant","message":{"content":"non un array"}}""")]
    public void Un_evento_sconosciuto_o_malformato_non_produce_nulla(string json)
    {
        Assert.Empty(ClaudeCodeStreamTranslator.Translate(Event(json)));
    }
}
