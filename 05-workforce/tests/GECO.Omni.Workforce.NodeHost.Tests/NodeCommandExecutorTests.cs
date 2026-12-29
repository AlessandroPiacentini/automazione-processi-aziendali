using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using GECO.Omni.Workforce.NodeAgent;
using GECO.Omni.Workforce.NodeHost;
using GECO.Omni.Workforce.Provisioning;
using GECO.Omni.Workforce.Scheduling;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GECO.Omni.Workforce.NodeHost.Tests;

/// <summary>L'esecutore dei comandi sul nodo (ADR-014): cosa materializza, cosa rifiuta, cosa pubblica.</summary>
public sealed class NodeCommandExecutorTests : IDisposable
{
    private const string Control = "http://127.0.0.1:5199";
    private static readonly string Token = new('a', 40);

    private sealed class Runtime : IAgentRuntime
    {
        public List<AgentRunRequest> Requests { get; } = [];
        public Func<AgentRunRequest, CancellationToken, IAsyncEnumerable<AgentRunEvent>> Script { get; set; } = Done;
        public string? McpDuringRun;
        public string? SettingsDuringRun;

        public IAsyncEnumerable<AgentRunEvent> RunAsync(AgentRunRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            McpDuringRun = File.ReadAllText(Path.Combine(request.ManagedConfigDirectory, "mcp.json"));
            SettingsDuringRun = File.ReadAllText(Path.Combine(request.ManagedConfigDirectory, "settings.json"));
            return Script(request, ct);
        }

        public static async IAsyncEnumerable<AgentRunEvent> Done(AgentRunRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            yield return new AgentSessionStarted(request.SessionId.ToString(), request.Model, [], []);
            yield return new AgentUsageObserved("m1", new TokenUsage(10, 5, 0, 0));
            await Task.Yield();
            yield return new AgentRunCompleted(new AgentRunResult { IsError = false, Text = "ok", Turns = 1 });
        }
    }

    private sealed class Sink : IRunEventSink
    {
        public List<AgentRunEvent> Events { get; } = [];
        public ValueTask PostAsync(string runId, IReadOnlyList<AgentRunEvent> events, CancellationToken ct = default)
        {
            lock (Events) Events.AddRange(events);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Wake : IWakeSender
    {
        public List<(string Mac, string? Broadcast)> Sent { get; } = [];
        public ValueTask SendAsync(string mac, string? broadcast, string? viaNodeId = null, CancellationToken ct = default)
        {
            Sent.Add((mac, broadcast));
            return ValueTask.CompletedTask;
        }
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-nodehost-" + Guid.NewGuid().ToString("N"));
    private readonly Runtime _runtime = new();
    private readonly Wake _wake = new();
    private readonly Sink _sink = new();
    private readonly NodeHostOptions _options;
    private readonly string _repo;
    private readonly NodeCommandExecutor _executor;

    public NodeCommandExecutorTests()
    {
        Directory.CreateDirectory(_dir);
        _repo = Path.Combine(_dir, "repo");
        Directory.CreateDirectory(_repo);
        Git(_repo, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(_repo, "README.md"), "uno\n");
        Git(_repo, "add", ".");
        Git(_repo, "commit", "-q", "-m", "iniziale");
        _options = new NodeHostOptions
        {
            ControlPlane = Control,
            NodeId = "node.pc-fisso",
            DataDirectory = Path.Combine(_dir, "data"),
            Repositories = new Dictionary<string, string> { ["sandbox"] = _repo },
            McpServers = new Dictionary<string, NodeMcpServer> { ["geco-calendar"] = new() { Command = "C:/geco/calendar.exe" } },
            WakeRelay = true,
        };
        _executor = new NodeCommandExecutor(_options, "C:/node/tools/hookrelay/HookRelay.exe", "C:/node/tools/geco-bus/Bus.dll", _runtime, new GitWorkspaceProvider(_options.Repositories), _wake, NullLogger.Instance);
    }

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_dir, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
    }

    private static string Git(string cwd, params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-c", "user.name=Test", "-c", "user.email=test@example.com" }.Concat(args))
            info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var output = p.StandardOutput.ReadToEnd();
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"git {string.Join(' ', args)}: {error}");
        return output;
    }

    private static RunTurnSpec Spec(Func<RunTurnSpec, RunTurnSpec>? change = null)
    {
        var spec = new RunTurnSpec("run1", "task1", "personale", "ops.dev", Guid.NewGuid(), false, "Fai il lavoro", "haiku", 120, ["Bash", "Read"], ["Bash(git *)", "Read"], false, [],
            "# CLAUDE.md di ops.dev", Control + "/hooks/pre-tool-use", Control + "/bus/", Token, null);
        return change is null ? spec : change(spec);
    }

    private static NodeCommandEnvelope Command(string kind, object payload) => new("cmd1", kind, JsonSerializer.SerializeToElement(payload, NodeJson.Options));

    private Task<NodeCommandResult> Run(RunTurnSpec spec) => _executor.HandleAsync(Command(NodeCommandKinds.Run, spec), _sink, CancellationToken.None);

    [Fact]
    public async Task Il_turno_materializza_la_configurazione_sul_nodo_pubblica_gli_eventi_e_toglie_il_token()
    {
        var result = await Run(Spec());

        Assert.True(result.Ok, result.Error);
        var request = Assert.Single(_runtime.Requests);
        Assert.StartsWith(Path.Combine(_dir, "data", "agents", "personale", "ops.dev"), request.WorkingDirectory, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("# CLAUDE.md di ops.dev", File.ReadAllText(Path.Combine(request.ManagedConfigDirectory, "instructions.md"))); // le istruzioni stanno nella cartella gestita
        Assert.False(File.Exists(Path.Combine(request.WorkingDirectory, "CLAUDE.md")));                                               // non in quella in cui scrive l'agente
        // la configurazione sta FUORI dalla cartella in cui l'agente scrive
        Assert.DoesNotContain(request.WorkingDirectory, request.ManagedConfigDirectory, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("timeout 9", _runtime.SettingsDuringRun, StringComparison.Ordinal);
        Assert.Contains(Control + "/hooks/pre-tool-use", _runtime.SettingsDuringRun, StringComparison.Ordinal);
        Assert.Contains("Bash(git *)", _runtime.SettingsDuringRun, StringComparison.Ordinal);
        Assert.Contains(Token, _runtime.McpDuringRun, StringComparison.Ordinal);
        Assert.Contains(Control + "/bus/", _runtime.McpDuringRun, StringComparison.Ordinal);
        // a fine turno il token non resta su disco
        Assert.False(File.Exists(Path.Combine(request.ManagedConfigDirectory, "mcp.json")));
        Assert.Equal(["AgentSessionStarted", "AgentUsageObserved", "AgentRunCompleted"], _sink.Events.Select(e => e.GetType().Name));
        Assert.Empty(_executor.ActiveTaskIds);
    }

    [Theory]
    [InlineData("hook_altrui")]
    [InlineData("bus_altrui")]
    [InlineData("schema_diverso")]
    [InlineData("tool_sconosciuto")]
    [InlineData("token_corto")]
    [InlineData("agente_con_percorso")]
    [InlineData("tenant_con_percorso")]
    [InlineData("mcp_sconosciuto")]
    [InlineData("worktree_fuori")]
    public async Task Un_comando_che_esce_da_cio_che_il_nodo_accetta_e_rifiutato_senza_eseguire_nulla(string caso)
    {
        var spec = Spec(s => caso switch
        {
            "hook_altrui" => s with { HookEndpoint = "http://evil.example/hooks/pre-tool-use" },
            "bus_altrui" => s with { BusEndpoint = "http://127.0.0.1:6000/bus/" },
            "schema_diverso" => s with { HookEndpoint = "https://127.0.0.1:5199/hooks/pre-tool-use" },
            "tool_sconosciuto" => s with { BuiltInTools = ["Bash", "FormatDisk"] },
            "token_corto" => s with { BusToken = "abc" },
            "agente_con_percorso" => s with { AgentId = "../../x" },
            "tenant_con_percorso" => s with { TenantId = "a/b" },
            "mcp_sconosciuto" => s with { OtherMcpServers = ["server-inventato"] },
            _ => s with { WorkspacePath = Path.Combine(_dir, "altrove") },
        });

        var result = await Run(spec);

        Assert.False(result.Ok);
        Assert.Empty(_runtime.Requests);
        Assert.Empty(_sink.Events);
        Assert.False(Directory.Exists(Path.Combine(_dir, "data", "agents", "..")) && Directory.Exists(Path.Combine(_dir, "x")));
    }

    [Fact]
    public async Task Un_errore_del_runtime_diventa_un_esito_di_errore_senza_il_messaggio_dell_eccezione()
    {
        _runtime.Script = (_, _) => throw new InvalidOperationException("dati riservati del cliente");

        var result = await Run(Spec());

        Assert.True(result.Ok);
        var done = Assert.IsType<AgentRunCompleted>(Assert.Single(_sink.Events));
        Assert.True(done.Result.IsError);
        Assert.DoesNotContain("riservati", done.Result.ErrorDetail, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_dir, "data", "managed", "personale", "ops.dev", "mcp.json")));
    }

    [Fact]
    public async Task Un_turno_tolto_al_nodo_viene_interrotto_e_il_task_non_risulta_piu_attivo()
    {
        var started = new TaskCompletionSource();
        _runtime.Script = (_, ct) => Blocked(started, ct);
        var run = Run(Spec());
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(["task1"], _executor.ActiveTaskIds);

        _executor.CancelTask("task1");

        Assert.True((await run.WaitAsync(TimeSpan.FromSeconds(10))).Ok);
        Assert.Empty(_executor.ActiveTaskIds);
        var done = Assert.IsType<AgentRunCompleted>(Assert.Single(_sink.Events, e => e is AgentRunCompleted)); // chi aspetta il turno lo vede chiudersi, non resta appeso
        Assert.True(done.Result.IsError);
        Assert.False(done.Result.NodeLost);
    }

    private static async IAsyncEnumerable<AgentRunEvent> Blocked(TaskCompletionSource started, [EnumeratorCancellation] CancellationToken ct)
    {
        yield return new AgentSessionStarted("s", "haiku", [], []);
        started.TrySetResult();
        await Task.Delay(Timeout.Infinite, ct);
        yield return new AgentRunCompleted(new AgentRunResult { IsError = false });
    }

    [Fact]
    public async Task Il_worktree_si_prepara_e_si_descrive_sul_nodo_e_un_percorso_fuori_dai_dati_del_nodo_e_rifiutato()
    {
        var prepared = await _executor.HandleAsync(Command(NodeCommandKinds.PrepareWorkspace, new PrepareWorkspaceSpec("personale", "ops.dev", null, "sandbox", "HEAD", "thread-1")), _sink, CancellationToken.None);
        Assert.True(prepared.Ok, prepared.Error);
        var lease = prepared.Payload!.Value.Deserialize<WorkspaceLease>(NodeJson.Options)!;
        Assert.StartsWith(Path.Combine(_dir, "data", "agents", "personale", "ops.dev", "workspace"), lease.Path, StringComparison.OrdinalIgnoreCase);

        File.WriteAllText(Path.Combine(lease.Path, "Nuovo.cs"), "class Nuovo {}\n");
        var described = await _executor.HandleAsync(Command(NodeCommandKinds.DescribeChanges, new DescribeChangesSpec(lease.Path, lease.Branch, lease.BaseCommit)), _sink, CancellationToken.None);
        Assert.True(described.Ok, described.Error);
        Assert.Contains("Nuovo.cs", described.Payload!.Value.Deserialize<WorkspaceChanges>(NodeJson.Options)!.Summary, StringComparison.Ordinal);

        var outside = await _executor.HandleAsync(Command(NodeCommandKinds.DescribeChanges, new DescribeChangesSpec(_repo, "main", "HEAD")), _sink, CancellationToken.None);
        Assert.False(outside.Ok); // il repository principale non è un worktree del nodo
        var unknownRepo = await _executor.HandleAsync(Command(NodeCommandKinds.PrepareWorkspace, new PrepareWorkspaceSpec("personale", "ops.dev", null, "non-esiste", "HEAD", "t")), _sink, CancellationToken.None);
        Assert.False(unknownRepo.Ok);
    }

    [Fact]
    public async Task Il_wake_on_lan_parte_solo_da_un_nodo_configurato_come_relay()
    {
        var ok = await _executor.HandleAsync(Command(NodeCommandKinds.Wake, new WakeSpec("02:00:00:00:00:01", "192.168.1.255")), _sink, CancellationToken.None);
        Assert.True(ok.Ok);
        Assert.Equal([("02:00:00:00:00:01", (string?)"192.168.1.255")], _wake.Sent);

        var notRelay = new NodeCommandExecutor(new NodeHostOptions { ControlPlane = Control, NodeId = "node.x", DataDirectory = _options.DataDirectory, WakeRelay = false }, "r", "b", _runtime, new GitWorkspaceProvider(new Dictionary<string, string>()), _wake, NullLogger.Instance);
        var denied = await notRelay.HandleAsync(Command(NodeCommandKinds.Wake, new WakeSpec("02:00:00:00:00:01", null)), _sink, CancellationToken.None);
        Assert.False(denied.Ok);
        Assert.Single(_wake.Sent);
    }

    [Fact]
    public async Task Un_comando_sconosciuto_e_rifiutato()
    {
        Assert.False((await _executor.HandleAsync(Command("format_disk", new { }), _sink, CancellationToken.None)).Ok);
    }

    [Fact]
    public async Task Il_pacchetto_magico_arriva_davvero_in_udp_con_il_mac_giusto()
    {
        using var listener = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        await new UdpWakeSender(port).SendAsync("02:00:00:00:00:01", "127.0.0.1");

        var received = await listener.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(102, received.Buffer.Length);
        Assert.All(received.Buffer.Take(6), b => Assert.Equal(0xFF, b));
        Assert.Equal(new byte[] { 0x02, 0x00, 0x00, 0x00, 0x00, 0x01 }, received.Buffer.Skip(6).Take(6).ToArray());
    }

    [Fact]
    public void Gli_eventi_di_un_turno_viaggiano_senza_perdere_nulla()
    {
        AgentRunEvent[] events =
        [
            new AgentSessionStarted("s1", "haiku", ["Bash"], ["geco-bus"]),
            new AgentTextProduced("ciao"),
            new AgentToolCallRequested("t1", "Bash", JsonSerializer.SerializeToElement(new { command = "git status" })),
            new AgentToolCallCompleted("t1", false, "ok"),
            new AgentUsageObserved("m1", new TokenUsage(1, 2, 3, 4)),
            new PlanUsageObserved([new PlanUsageWindow("5h", 0.4, DateTimeOffset.Parse("2026-11-17T12:00:00Z"), "ok")]),
            new AgentRunCompleted(new AgentRunResult { IsError = true, ErrorDetail = "x", Turns = 3, NodeLost = true, Denials = [new DeniedToolCall("t9", "WebFetch")], Duration = TimeSpan.FromSeconds(7), Usage = new TokenUsage(9, 8, 7, 6) }),
        ];

        var json = JsonSerializer.Serialize(new RunEventBatch(events), NodeJson.Options);
        var back = JsonSerializer.Deserialize<RunEventBatch>(json, NodeJson.Options)!;

        Assert.Equal(events.Select(e => e.GetType()), back.Events.Select(e => e.GetType()));
        Assert.Equal("git status", ((AgentToolCallRequested)back.Events[2]).Input.GetProperty("command").GetString());
        var done = ((AgentRunCompleted)back.Events[^1]).Result;
        Assert.True(done.NodeLost);
        Assert.Equal(new TokenUsage(9, 8, 7, 6), done.Usage);
        Assert.Equal("WebFetch", Assert.Single(done.Denials).ToolName);
        Assert.Equal(TimeSpan.FromSeconds(7), done.Duration);
        Assert.Equal(0.4, ((PlanUsageObserved)back.Events[5]).Windows[0].Utilization);
    }
}
