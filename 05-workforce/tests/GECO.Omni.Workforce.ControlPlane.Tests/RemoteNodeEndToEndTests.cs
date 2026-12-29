using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GECO.Omni.Workforce.ControlPlane;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.NodeAgent;
using GECO.Omni.Workforce.NodeHost;
using GECO.Omni.Workforce.Orchestration;
using GECO.Omni.Workforce.Provisioning;
using GECO.Omni.Workforce.Scheduling;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using NodeAgentClass = GECO.Omni.Workforce.NodeAgent.NodeAgent;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>
/// I criteri di accettazione dei nodi remoti con tre nodi veri che parlano HTTP col control plane vero: il server di casa (che ospita il control plane), il relay sempre acceso
/// sulla LAN e il PC fisso, spento. Fa finta solo l'hardware (il pacchetto Wake-on-LAN accende il «PC» avviando il suo Node Agent) e Claude Code (uno script che fa ciò che farebbe l'agente
/// attraverso gli stessi endpoint). Git e il worktree sono veri.
/// </summary>
public sealed class RemoteNodeEndToEndTests : IAsyncLifetime
{
    private const string Server = "node.casa-server";
    private const string Pc = "node.pc-fisso";
    private const string Relay = "node.relay-casa";
    private const string PcMac = "02:00:00:00:00:01";

    private sealed class OffsetClock : TimeProvider
    {
        private long _offsetTicks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + TimeSpan.FromTicks(Interlocked.Read(ref _offsetTicks));
        public void Jump(TimeSpan by) => Interlocked.Add(ref _offsetTicks, by.Ticks);
    }

    private sealed class NeverRuntime : IAgentRuntime
    {
        public int Calls;
        public IAsyncEnumerable<AgentRunEvent> RunAsync(AgentRunRequest request, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Calls);
            throw new InvalidOperationException("Il runtime del server non deve eseguire turni di un nodo remoto.");
        }
    }

    private sealed class RecordingWake : IWakeSender
    {
        public List<string> Macs { get; } = [];
        public Func<Task>? OnSend { get; set; }

        public async ValueTask SendAsync(string mac, string? broadcast, string? viaNodeId = null, CancellationToken ct = default)
        {
            lock (Macs) Macs.Add(mac);
            if (OnSend is { } hardware)
                await hardware().ConfigureAwait(false); // l'«hardware»: il PC si accende
        }
    }

    private sealed class FixedProbe(params string[] capabilities) : ICapabilityProbe
    {
        public ValueTask<IReadOnlyList<string>> DetectAsync(CancellationToken ct) => ValueTask.FromResult<IReadOnlyList<string>>(capabilities);
    }

    private sealed class RunningNode(CancellationTokenSource stop, Task loop)
    {
        public async Task StopAsync()
        {
            await stop.CancelAsync();
            await loop.WaitAsync(TimeSpan.FromSeconds(15));
            stop.Dispose();
        }
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-remote-" + Guid.NewGuid().ToString("N"));
    private readonly OffsetClock _clock = new();
    private readonly NeverRuntime _serverRuntime = new();
    private readonly RecordingWake _hardware = new();
    private FakeTelegram _tg = null!;
    private WebApplication _app = null!;
    private ControlPlaneParts _parts = null!;
    private Uri _host = null!;
    private Uri _nodeUrl = null!; // come i nodi raggiungono il control plane: l'indirizzo Tailscale se c'è (ADR-015), altrimenti loopback
    private string _repo = null!;
    private string _pcKey = null!;
    private string _relayKey = null!;
    private RunningNode? _pcNode;
    private RunningNode? _relayNode;

    /// <summary>Cosa fa «l'agente» sul PC a ogni turno (di default completa il task con un commit).</summary>
    private Func<AgentRunRequest, string, CancellationToken, Task> _agentScript = null!;

    public async Task InitializeAsync()
    {
        _tg = await FakeTelegram.StartAsync();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "relay.exe"), "x");
        File.WriteAllText(Path.Combine(_dir, "bus.exe"), "x");
        _repo = Path.Combine(_dir, "repo");
        Directory.CreateDirectory(_repo);
        Git(_repo, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(_repo, "README.md"), "progetto di prova\n");
        Git(_repo, "add", ".");
        Git(_repo, "commit", "-q", "-m", "iniziale");

        // l'organizzazione vera del repository, con i tre nodi di questo scenario al posto di quelli reali
        var configRoot = Path.Combine(_dir, "workforce");
        CopyDirectory(Path.Combine(RepoRoot(), "workforce"), configRoot);
        var nodes = Path.Combine(configRoot, "nodes");
        foreach (var f in Directory.GetFiles(nodes)) File.Delete(f);
        File.WriteAllText(Path.Combine(nodes, "server.node.yaml"), NodeYaml(Server, "server", true, "claude-code", wol: null));
        File.WriteAllText(Path.Combine(nodes, "pc.node.yaml"), NodeYaml(Pc, "workstation", false, "claude-code, repo:progetti-personali, connettore:google-calendar", wol: $"wake_on_lan: {{ mac: \"{PcMac}\", via: {Relay}, broadcast: \"127.0.0.1\" }}"));
        File.WriteAllText(Path.Combine(nodes, "relay.node.yaml"), NodeYaml(Relay, "server", true, "claude-code", wol: null));

        int port;
        using (var l = new TcpListener(IPAddress.Loopback, 0)) { l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; }
        _host = new Uri($"http://127.0.0.1:{port}");
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "cp"),
            ConfigRoot = configRoot,
            Listen = _host.AbsoluteUri,
            HookRelayPath = Path.Combine(_dir, "relay.exe"),
            McpBusPath = Path.Combine(_dir, "bus.exe"),
            Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = 1, ApiBase = _tg.BaseAddress.AbsoluteUri },
            Claude = new ClaudeSettings { Path = Path.Combine(_dir, "claude-che-non-esiste.exe"), UseClassifier = false },
            McpServers = new Dictionary<string, McpServerSettings> { ["geco-calendar"] = new() { Command = "C:/geco/calendar.exe" } },
            UseScheduler = true,
            LocalNode = new LocalNodeSettings { Id = Server, Capabilities = ["claude-code"] },
            Tailscale = new TailscaleSettings { Enabled = TailnetAddress.FindLocal() is not null },
        };
        _app = ControlPlaneApp.Build(settings, new ControlPlaneOverrides { Runtime = _serverRuntime, DisableBackgroundLoops = true, SkipClaudeCheck = true, Time = _clock });
        _parts = _app.Services.GetRequiredService<ControlPlaneParts>();
        _nodeUrl = _parts.PublicUri;
        await _app.StartAsync();

        _pcKey = _parts.Nodes.Keys.Enroll(Pc);
        _relayKey = _parts.Nodes.Keys.Enroll(Relay);
        _parts.Nodes.Nodes.Register(Server, ["claude-code"], _clock.GetUtcNow());
        _agentScript = CompleteWithCommit;
    }

    public async Task DisposeAsync()
    {
        if (_pcNode is not null) await _pcNode.StopAsync();
        if (_relayNode is not null) await _relayNode.StopAsync();
        await _app.StopAsync();
        await _app.DisposeAsync();
        await _tg.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try
        {
            foreach (var f in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_dir, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
    }

    // ───────────── i due criteri di accettazione ─────────────

    [Fact]
    public async Task Con_il_PC_spento_un_task_di_sviluppo_si_accoda_il_PC_si_sveglia_via_relay_e_il_task_si_completa()
    {
        StartRelay();
        await Until(() => _parts.Nodes.Nodes.Find(Relay)!.IsReachable);
        _hardware.OnSend = async () => { StartPc(); await Task.CompletedTask; }; // il pacchetto «accende» il PC
        Assert.False(_parts.Nodes.Nodes.Find(Pc)!.IsReachable);
        var id = await QueueDevTask();

        await _parts.Runner.RunOnceAsync(); // il PC è spento: il task si accoda e parte il risveglio

        Assert.Equal([PcMac], _hardware.Macs);                       // il pacchetto l'ha inviato il RELAY, per il MAC del PC
        Assert.Contains(await Audit(), e => e.Event.Type == "node.wake");
        Assert.Empty(await _parts.Bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1), CancellationToken.None).AsTask().ContinueWith(t => t.Result.Where(m => m.Type == MessageType.Complete).ToList()));

        await Until(() => _parts.Nodes.Nodes.Find(Pc)!.IsReachable); // il PC si è acceso e si è registrato
        _clock.Jump(TimeSpan.FromSeconds(6));
        await _parts.Runner.RunOnceAsync();                           // ora il task parte sul PC

        var task = (await _parts.Nodes.Scheduler.GetTaskAsync(id))!;
        Assert.Equal(ScheduledTaskState.Completed, task.State);
        Assert.Equal(Pc, task.NodeId);
        Assert.Equal(0, _serverRuntime.Calls);                        // sul server non ha girato nulla
        Assert.Equal(0, _parts.Nodes.Nodes.Find(Pc)!.ActiveSessions);
        // il lavoro sta in un worktree del PC, su un ramo dedicato; il repository principale non si è mosso
        Assert.Equal("main", Git(_repo, "rev-parse", "--abbrev-ref", "HEAD").Trim());
        var branch = Git(_repo, "branch", "--list", "workforce/ops.dev/*").Replace("*", string.Empty).Replace("+", string.Empty).Trim();
        Assert.Contains("aggiunge hello", Git(_repo, "log", "--oneline", branch), StringComparison.Ordinal);
        // il CEO riceve il report con il diff, e nulla è stato pubblicato
        var toUser = await _parts.Bus.LeaseAsync(AddressKind.User, 50, TimeSpan.FromMinutes(1));
        var report = Assert.Single(toUser, m => m.Type == MessageType.Notify && m.Payload.GetProperty("testo").GetString()!.Contains("hello.txt", StringComparison.Ordinal));
        Assert.Contains("per il push serve la tua approvazione", report.Payload.GetProperty("testo").GetString(), StringComparison.Ordinal);
        Assert.Contains(toUser, m => m.Type == MessageType.Complete);
        var audit = await Audit();
        Assert.Contains(audit, e => e.Event.Type == AuditEventTypes.TaskAssigned && e.Event.Actor == "system:scheduler" && e.Event.SubjectId == id);
        Assert.Contains(audit, e => e.Event.Type == AuditEventTypes.TaskCompleted && e.Event.SubjectId == id);
        Assert.True((await _parts.Audit.VerifyAsync("personale")).Intact);
    }

    [Fact]
    public async Task Se_il_nodo_cade_a_meta_task_il_task_torna_in_coda_documentato_nell_audit_e_si_completa_al_ritorno_del_nodo()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRun = true;
        _agentScript = async (request, token, ct) =>
        {
            if (firstRun)
            {
                firstRun = false;
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct); // il PC «si spegne» mentre lavora
            }
            await CompleteWithCommit(request, token, ct);
        };
        StartPc();
        await Until(() => _parts.Nodes.Nodes.Find(Pc)!.IsReachable);
        var id = await QueueDevTask();

        var turn = Task.Run(() => _parts.Runner.RunOnceAsync());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(ScheduledTaskState.Running, (await _parts.Nodes.Scheduler.GetTaskAsync(id))!.State);

        await _pcNode!.StopAsync();                  // caduta del nodo: niente più heartbeat
        _pcNode = null;
        _clock.Jump(TimeSpan.FromSeconds(100));      // tre heartbeat persi
        await _parts.Nodes.Scheduler.TickAsync(TimeSpan.FromHours(12));
        await turn.WaitAsync(TimeSpan.FromSeconds(30)); // il turno si chiude come «nodo perso», senza dichiarare fallito il task

        var interrupted = (await _parts.Nodes.Scheduler.GetTaskAsync(id))!;
        Assert.Equal(ScheduledTaskState.Queued, interrupted.State);
        Assert.Null(interrupted.NodeId);
        Assert.Equal(1, interrupted.Attempts);
        var audit = await Audit();
        Assert.Contains(audit, e => e.Event.Type == "task.interrupted" && e.Event.SubjectId == id);
        Assert.Contains(audit, e => e.Event.Type == "task.requeued" && e.Event.SubjectId == id);
        Assert.Contains(audit, e => e.Event.Type == "task.node_lost" && e.Event.SubjectId.StartsWith("msg_", StringComparison.Ordinal));
        Assert.DoesNotContain(await _parts.Bus.LeaseAsync(AddressKind.User, 50, TimeSpan.FromMinutes(1)), m => m.Type == MessageType.Fail); // il CEO non vede un fallimento

        StartPc();                                    // il PC torna
        await Until(() => _parts.Nodes.Nodes.Find(Pc)!.IsReachable);
        _clock.Jump(TimeSpan.FromSeconds(6));
        await _parts.Runner.RunOnceAsync();

        var done = (await _parts.Nodes.Scheduler.GetTaskAsync(id))!;
        Assert.Equal(ScheduledTaskState.Completed, done.State);
        Assert.Equal(2, done.Attempts);
        Assert.Contains("aggiunge hello", Git(_repo, "log", "--oneline", Git(_repo, "branch", "--list", "workforce/ops.dev/*").Replace("*", string.Empty).Replace("+", string.Empty).Trim()), StringComparison.Ordinal);
        Assert.Equal(0, _serverRuntime.Calls);
    }

    [Fact]
    public async Task Un_task_che_gira_su_un_nodo_che_perde_la_connessione_ma_resta_vivo_viene_fermato_dal_nodo_stesso_quando_il_control_plane_glielo_toglie()
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _agentScript = async (_, _, ct) =>
        {
            entered.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { cancelled.TrySetResult(); throw; }
        };
        StartPc();
        await Until(() => _parts.Nodes.Nodes.Find(Pc)!.IsReachable);
        var id = await QueueDevTask();
        var turn = Task.Run(() => _parts.Runner.RunOnceAsync());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));

        // il CEO annulla il task: al prossimo heartbeat il nodo ferma Claude (niente lavoro doppio né sprecato)
        await _parts.Nodes.Scheduler.CancelAsync(id);

        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(ScheduledTaskState.Cancelled, (await _parts.Nodes.Scheduler.GetTaskAsync(id))!.State);
        await turn.WaitAsync(TimeSpan.FromSeconds(60));
    }

    // ───────────── supporto: nodi, agente, task ─────────────

    private void StartRelay() => _relayNode = StartNode(Relay, _relayKey, _hardwareRelayExecutor(), "claude-code");

    private NodeCommandExecutor _hardwareRelayExecutor() =>
        new(new NodeHostOptions { ControlPlane = _nodeUrl.AbsoluteUri.TrimEnd('/'), NodeId = Relay, DataDirectory = Path.Combine(_dir, "relay-data"), WakeRelay = true }, "r", "b", new NeverRuntime(),
            new GitWorkspaceProvider(new Dictionary<string, string>()), _hardware, NullLogger.Instance);

    private void StartPc()
    {
        if (_pcNode is not null) return;
        var options = new NodeHostOptions
        {
            ControlPlane = _nodeUrl.AbsoluteUri.TrimEnd('/'),
            NodeId = Pc,
            DataDirectory = Path.Combine(_dir, "pc-data"),
            Repositories = new Dictionary<string, string> { ["sandbox"] = _repo },
            McpServers = new Dictionary<string, NodeMcpServer> { ["geco-calendar"] = new() { Command = "C:/geco/calendar.exe" } },
        };
        var executor = new NodeCommandExecutor(options, "C:/pc/tools/hookrelay/HookRelay.exe", "C:/pc/tools/geco-bus/Bus.dll", new ScriptedAgent(this), new GitWorkspaceProvider(options.Repositories), new RecordingWake(), NullLogger.Instance);
        _pcNode = StartNode(Pc, _pcKey, executor, "claude-code", "repo:progetti-personali", "connettore:google-calendar");
    }

    private RunningNode StartNode(string nodeId, string key, NodeCommandExecutor executor, params string[] capabilities)
    {
        var http = new HttpClient { BaseAddress = _nodeUrl, Timeout = TimeSpan.FromSeconds(60) };
        var agent = new NodeAgentClass(new NodeAgentClient(http, nodeId, key), new NoTasks(), new FixedProbe(capabilities),
            new NodeAgentOptions { AcceptTasks = false, PollWaitSeconds = 1, HeartbeatInterval = TimeSpan.FromMilliseconds(200), MinBackoff = TimeSpan.FromMilliseconds(100) }, NullLogger.Instance, executor);
        var stop = new CancellationTokenSource();
        return new RunningNode(stop, Task.Run(() => agent.RunAsync(stop.Token)));
    }

    /// <summary>«Claude Code» sul PC: legge la configurazione che il nodo ha materializzato, agisce nel worktree e parla col control plane con gli stessi endpoint di <c>geco-bus</c>.</summary>
    private sealed class ScriptedAgent(RemoteNodeEndToEndTests test) : IAgentRuntime
    {
        public async IAsyncEnumerable<AgentRunEvent> RunAsync(AgentRunRequest request, [EnumeratorCancellation] CancellationToken ct = default)
        {
            yield return new AgentSessionStarted(request.SessionId.ToString(), request.Model, [], []);
            var mcp = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(request.ManagedConfigDirectory, "mcp.json"), ct))!;
            var token = mcp["mcpServers"]!["geco-bus"]!["env"]!["GECO_BUS_TOKEN"]!.GetValue<string>();
            await test._agentScript(request, token, ct);
            yield return new AgentRunCompleted(new AgentRunResult { IsError = false, Turns = 1, Usage = new TokenUsage(100, 50, 0, 0), Duration = TimeSpan.FromSeconds(1) });
        }
    }

    private async Task CompleteWithCommit(AgentRunRequest request, string token, CancellationToken ct)
    {
        // il turno gira nel worktree del task, preparato dal nodo
        Assert.Contains(Path.Combine("workspace"), request.WorkingDirectory, StringComparison.OrdinalIgnoreCase);
        // Come farebbe Claude Code: l'hook parte dal comando che il NODO ha scritto in settings.json (indirizzo del control plane + token del turno).
        await CallHookLikeClaudeAsync(request, ct);
        await File.WriteAllTextAsync(Path.Combine(request.WorkingDirectory, "hello.txt"), "ciao dal worktree\n", ct);
        Git(request.WorkingDirectory, "add", ".");
        Git(request.WorkingDirectory, "commit", "-q", "-m", "aggiunge hello");
        using var http = new HttpClient();
        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(_nodeUrl, "/bus/tools/complete_task"))
        {
            Content = new StringContent("""{"esito":"Fatto: hello.txt aggiunto","motivazione":"Compito svolto come richiesto"}""", Encoding.UTF8, "application/json"),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(message, ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(ct));
    }

    private async Task CallHookLikeClaudeAsync(AgentRunRequest request, CancellationToken ct)
    {
        var settings = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(request.ManagedConfigDirectory, "settings.json"), ct))!;
        var command = settings["hooks"]!["PreToolUse"]![0]!["hooks"]![0]!["command"]!.GetValue<string>();
        var url = System.Text.RegularExpressions.Regex.Match(command, "\"(http://[^\"]+/hooks/pre-tool-use[^\"]*)\"").Groups[1].Value;
        Assert.NotEmpty(url);
        Assert.StartsWith(_nodeUrl.GetLeftPart(UriPartial.Authority), url, StringComparison.Ordinal);       // l'hook punta al control plane raggiungibile dal nodo
        Assert.Contains("?t=", url, StringComparison.Ordinal);                                              // e porta il token del turno
        var payload = JsonSerializer.Serialize(new { hook_event_name = "PreToolUse", session_id = request.SessionId.ToString(), tool_name = "Bash", tool_input = new { command = "git status" }, tool_use_id = "tu1" });
        using var http = new HttpClient();
        using var response = await http.PostAsync(url, new StringContent(payload, Encoding.UTF8, "application/json"), ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("{}", (await response.Content.ReadAsStringAsync(ct)).Trim()); // consentito dal PolicyEngine del control plane
    }

    private async Task<string> QueueDevTask()
    {
        var id = Ids.New("msg");
        var message = new BusMessage(id, Ids.New("trc"), Ids.New("spn"), null, Ids.New("thr"), "personale", BusAddress.User, BusAddress.Agent("ops.dev"), MessageType.Task, NotificationPriority.Normal,
            TrustLevel.Internal, JsonSerializer.SerializeToElement(new { testo = "Aggiungi hello.txt" }), null, null, null, _clock.GetUtcNow());
        Assert.True((await _parts.Bus.PublishAsync(message)).Accepted);
        return id;
    }

    private async Task<IReadOnlyList<RecordedAuditEvent>> Audit() => await _parts.Audit.GetRecentAsync("personale", 200);

    private static async Task Until(Func<bool> condition, int seconds = 30)
    {
        var stop = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < stop)
        {
            if (condition()) return;
            await Task.Delay(50);
        }
        Assert.Fail("Condizione non raggiunta in tempo.");
    }

    private static string NodeYaml(string id, string tipo, bool always, string caps, string? wol) => string.Join("\n",
        "apiVersion: workforce.geco/v1", "kind: Node", "id: " + id, "tipo: " + tipo, "os: windows", "sempre_acceso: " + (always ? "true" : "false"), wol ?? string.Empty,
        "capacita: [" + caps + "]", "limiti: { sessioni_parallele: 2, sessioni_browser_parallele: 1 }", "tenant_ammessi: [personale]", "stato: attivo");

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

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Workforce.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Radice del repository non trovata.");
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
    }
}
