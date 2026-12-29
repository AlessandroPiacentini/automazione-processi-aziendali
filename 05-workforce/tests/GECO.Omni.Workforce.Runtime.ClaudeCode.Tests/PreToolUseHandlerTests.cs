using System.Text;
using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Runtime.ClaudeCode;
using Xunit;

namespace GECO.Omni.Workforce.Runtime.ClaudeCode.Tests;

public sealed class PreToolUseHandlerTests
{
    private static readonly AgentIdentity Calendario = new("ops.calendario", "personale");

    private sealed class Policy(Func<ToolCallRequest, ToolCallDecision> decide) : IPolicyEngine
    {
        public List<ToolCallRequest> Seen { get; } = [];

        public ValueTask<ToolCallDecision> EvaluateToolCallAsync(ToolCallRequest request, CancellationToken ct = default)
        {
            Seen.Add(request);
            return ValueTask.FromResult(decide(request));
        }
    }

    private static (ClaudeCodePreToolUseHandler Handler, Policy Policy, Guid Session) Setup(Func<ToolCallRequest, ToolCallDecision> decide)
    {
        var sessions = new InMemoryAgentSessionRegistry();
        var session = Guid.NewGuid();
        sessions.Register(new AgentSession(session, Calendario, "trc_test", "spn_test", "thr_test", TrustLevel.Internal, InMemoryAgentSessionRegistry.NewBusToken()));
        var policy = new Policy(decide);
        return (new ClaudeCodePreToolUseHandler(sessions, policy), policy, session);
    }

    private static ReadOnlyMemory<byte> Payload(Guid session, string tool = "Read", string evt = "PreToolUse", string extra = "") =>
        Encoding.UTF8.GetBytes($$"""{"hook_event_name":"{{evt}}","session_id":"{{session}}","tool_name":"{{tool}}","tool_input":{"file_path":"a.txt"},"tool_use_id":"toolu_1"{{extra}}}""");

    private static string? Decision(string json)
    {
        var root = JsonDocument.Parse(json).RootElement;
        return root.TryGetProperty("hookSpecificOutput", out var o) ? o.GetProperty("permissionDecision").GetString() : null;
    }

    [Fact]
    public async Task Un_consenso_del_PolicyEngine_lascia_decidere_ai_permessi_statici()
    {
        var (handler, _, session) = Setup(_ => new ToolCallDecision(ToolCallVerdict.Allow, "ok"));
        var json = await handler.HandleAsync(Payload(session));
        Assert.Equal(ClaudeCodePreToolUseHandler.NoDecision, json);
        Assert.Null(Decision(json));
    }

    [Fact]
    public async Task Una_negazione_del_PolicyEngine_arriva_con_il_motivo()
    {
        var (handler, _, session) = Setup(_ => new ToolCallDecision(ToolCallVerdict.Deny, "calendar.delete richiede approvazione"));
        var json = await handler.HandleAsync(Payload(session));
        Assert.Equal("deny", Decision(json));
        Assert.Contains("richiede approvazione", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task L_identita_viene_dalla_sessione_non_dal_payload()
    {
        var (handler, policy, session) = Setup(_ => new ToolCallDecision(ToolCallVerdict.Allow, "ok"));
        await handler.HandleAsync(Payload(session, extra: ""","agent":"staff.hr","tenant":"cliente-beta" """));
        var seen = Assert.Single(policy.Seen);
        Assert.Equal(Calendario, seen.Identity);
        Assert.Equal(session, seen.SessionId);
        Assert.Equal("a.txt", seen.Input.GetProperty("file_path").GetString());
    }

    [Fact]
    public async Task Una_sessione_non_registrata_e_negata_senza_chiedere_al_PolicyEngine()
    {
        var (handler, policy, _) = Setup(_ => new ToolCallDecision(ToolCallVerdict.Allow, "ok"));
        var json = await handler.HandleAsync(Payload(Guid.NewGuid()));
        Assert.Equal("deny", Decision(json));
        Assert.Empty(policy.Seen);
    }

    [Theory]
    [InlineData("")]
    [InlineData("non json")]
    [InlineData("[]")]
    [InlineData("""{"hook_event_name":"PreToolUse","tool_name":"Read"}""")]
    [InlineData("""{"hook_event_name":"PreToolUse","session_id":"non-un-guid","tool_name":"Read"}""")]
    public async Task Un_payload_illeggibile_o_incompleto_e_negato(string payload)
    {
        var (handler, policy, _) = Setup(_ => new ToolCallDecision(ToolCallVerdict.Allow, "ok"));
        var json = await handler.HandleAsync(Encoding.UTF8.GetBytes(payload));
        Assert.Equal("deny", Decision(json));
        Assert.Empty(policy.Seen);
    }

    [Fact]
    public async Task Un_payload_senza_tool_e_negato()
    {
        var (handler, _, session) = Setup(_ => new ToolCallDecision(ToolCallVerdict.Allow, "ok"));
        Assert.Equal("deny", Decision(await handler.HandleAsync(Payload(session, tool: ""))));
    }

    [Fact]
    public async Task Un_evento_diverso_da_PreToolUse_e_negato()
    {
        var (handler, _, session) = Setup(_ => new ToolCallDecision(ToolCallVerdict.Allow, "ok"));
        Assert.Equal("deny", Decision(await handler.HandleAsync(Payload(session, evt: "PostToolUse"))));
    }

    [Fact]
    public async Task Un_errore_del_PolicyEngine_e_una_negazione()
    {
        var (handler, _, session) = Setup(_ => throw new InvalidOperationException("db giù"));
        var json = await handler.HandleAsync(Payload(session));
        Assert.Equal("deny", Decision(json));
        Assert.DoesNotContain("db giù", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_payload_troppo_grande_e_negato()
    {
        var (handler, _, _) = Setup(_ => new ToolCallDecision(ToolCallVerdict.Allow, "ok"));
        var big = new byte[ClaudeCodePreToolUseHandler.MaxPayloadBytes + 1];
        Assert.Equal("deny", Decision(await handler.HandleAsync(big)));
    }

    [Fact]
    public void I_settings_gestiti_mettono_l_hook_command_su_tutti_i_tool_e_dontAsk()
    {
        var json = ClaudeCodeManagedSettings.Settings(ClaudeCodeManagedSettings.HookCommand(@"C:\wf\HookRelay.exe", new Uri("http://127.0.0.1:9/h")), ["Read"]);
        var root = JsonDocument.Parse(json).RootElement;
        var hook = root.GetProperty("hooks").GetProperty("PreToolUse")[0];
        Assert.Equal("*", hook.GetProperty("matcher").GetString());
        Assert.Equal("command", hook.GetProperty("hooks")[0].GetProperty("type").GetString());
        Assert.Equal("timeout 9 \"C:/wf/HookRelay.exe\" \"http://127.0.0.1:9/h\" || exit 2", hook.GetProperty("hooks")[0].GetProperty("command").GetString());
        Assert.Equal("dontAsk", root.GetProperty("permissions").GetProperty("defaultMode").GetString());
        Assert.False(root.GetProperty("disableAllHooks").GetBoolean());
    }

    [Fact]
    public void Il_comando_dell_hook_finisce_sempre_con_la_guardia_exit_2()
    {
        // Senza la guardia, un relay mancante (bash: 127) lascerebbe passare la tool call.
        Assert.EndsWith(" || exit 2", ClaudeCodeManagedSettings.HookCommand("C:/wf/relay.dll", new Uri("http://127.0.0.1:9/h")), StringComparison.Ordinal);
        Assert.StartsWith("timeout 9 dotnet ", ClaudeCodeManagedSettings.HookCommand("C:/wf/relay.dll", new Uri("http://127.0.0.1:9/h")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("C:/wf/re\"lay.exe")]
    [InlineData("C:/wf/$(rm -rf ~)/relay.exe")]
    [InlineData("C:/wf/`id`/relay.exe")]
    public void Un_percorso_del_relay_che_la_shell_interpreterebbe_e_rifiutato(string path)
    {
        Assert.Throws<ArgumentException>(() => ClaudeCodeManagedSettings.HookCommand(path, new Uri("http://127.0.0.1:9/h")));
    }
}
