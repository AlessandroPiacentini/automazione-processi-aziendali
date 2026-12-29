using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using GECO.Omni.Workforce.ControlPlane;
using GECO.Omni.Workforce.NodeAgent;
using GECO.Omni.Workforce.Scheduling;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using NodeAgentClass = GECO.Omni.Workforce.NodeAgent.NodeAgent;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>Node Agent vero contro il control plane vero (HTTP su loopback), con i manifest dei nodi del repository (ADR-012).</summary>
public sealed class NodeProtocolTests : IAsyncLifetime
{
    private const string Pc = "node.pc-fisso";
    private static readonly string[] Caps = ["claude-code", "repo:progetti-personali"];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-node-" + Guid.NewGuid().ToString("N"));
    private FakeTelegram _tg = null!;
    private WebApplication _app = null!;
    private ControlPlaneParts _parts = null!;
    private Uri _host = null!;

    private sealed class Probe(params string[] caps) : ICapabilityProbe
    {
        public ValueTask<IReadOnlyList<string>> DetectAsync(CancellationToken ct) => ValueTask.FromResult<IReadOnlyList<string>>(caps);
    }

    private sealed class Executor(Func<NodeTaskAssignment, ITaskReporter, CancellationToken, Task<TaskOutcome>> run) : ITaskExecutor
    {
        public List<string> Started { get; } = [];
        public Task<TaskOutcome> ExecuteAsync(NodeTaskAssignment task, ITaskReporter reporter, CancellationToken ct)
        {
            lock (Started) Started.Add(task.TaskId);
            return run(task, reporter, ct);
        }
    }

    public async Task InitializeAsync()
    {
        _tg = await FakeTelegram.StartAsync();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "relay.exe"), "x");
        File.WriteAllText(Path.Combine(_dir, "bus.exe"), "x");
        int port;
        using (var l = new TcpListener(IPAddress.Loopback, 0)) { l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; }
        _host = new Uri($"http://127.0.0.1:{port}");
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "data"),
            Listen = _host.AbsoluteUri,
            HookRelayPath = Path.Combine(_dir, "relay.exe"),
            McpBusPath = Path.Combine(_dir, "bus.exe"),
            Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = 1, ApiBase = _tg.BaseAddress.AbsoluteUri },
            Claude = new ClaudeSettings { UseClassifier = false },
            McpServers = new Dictionary<string, McpServerSettings> { ["geco-calendar"] = new() { Command = "C:/geco/calendar.exe" } },
        };
        _app = ControlPlaneApp.Build(settings, new ControlPlaneOverrides { DisableBackgroundLoops = true, SkipClaudeCheck = true, WakeSender = new NoWake() });
        _parts = _app.Services.GetRequiredService<ControlPlaneParts>();
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        await _tg.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private sealed class NoWake : IWakeSender
    {
        public ValueTask SendAsync(string mac, string? broadcast, string? viaNodeId = null, CancellationToken ct = default) => ValueTask.CompletedTask;
    }

    private NodeApi Api => _parts.Nodes;

    private NodeAgentClass Agent(string key, Executor exec, string nodeId = Pc, TimeSpan? heartbeat = null) =>
        new(new NodeAgentClient(new HttpClient { BaseAddress = _host, Timeout = TimeSpan.FromSeconds(60) }, nodeId, key), exec, new Probe(Caps),
            new NodeAgentOptions { PollWaitSeconds = 1, HeartbeatInterval = heartbeat ?? TimeSpan.FromMilliseconds(200), MinBackoff = TimeSpan.FromMilliseconds(100) });

    private static async Task Until(Func<Task<bool>> condition, int seconds = 15)
    {
        var stop = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < stop)
        {
            if (await condition()) return;
            await Task.Delay(50);
        }
        Assert.Fail("Condizione non raggiunta in tempo.");
    }

    private async Task<ScheduledTaskState> StateOf(string id) => (await Api.Scheduler.GetTaskAsync(id))!.State;

    [Fact]
    public async Task Un_task_viene_assegnato_eseguito_con_checkpoint_e_concluso_dal_nodo()
    {
        var key = Api.Keys.Enroll(Pc);
        var exec = new Executor(async (t, rep, ct) =>
        {
            await rep.CheckpointAsync("passo-1", ct);
            return new TaskOutcome(true);
        });
        using var cts = new CancellationTokenSource();
        var agent = Agent(key, exec);
        var run = agent.RunAsync(cts.Token);

        await Until(() => Task.FromResult(Api.Nodes.Find(Pc)!.IsReachable));
        await Api.Scheduler.SubmitAsync("t1", "personale", "ops.dev", Caps);
        var report = await Api.Scheduler.TickAsync(TimeSpan.FromHours(12));
        Assert.Equal(Pc, Assert.Single(report.Assigned).NodeId);

        await Until(async () => await StateOf("t1") == ScheduledTaskState.Completed);
        Assert.Equal("passo-1", (await Api.Scheduler.GetTaskAsync("t1"))!.Checkpoint);
        Assert.Equal(["t1"], exec.Started);
        Assert.Equal(0, Api.Nodes.Find(Pc)!.ActiveSessions);

        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10)); // si chiude in modo pulito
    }

    [Fact]
    public async Task Se_il_control_plane_toglie_il_task_al_nodo_l_esecuzione_viene_interrotta_e_nessun_esito_arriva()
    {
        var key = Api.Keys.Enroll(Pc);
        var entered = new TaskCompletionSource();
        var cancelled = new TaskCompletionSource();
        var exec = new Executor(async (t, rep, ct) =>
        {
            entered.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { cancelled.TrySetResult(); throw; }
            return new TaskOutcome(true);
        });
        using var cts = new CancellationTokenSource();
        _ = Agent(key, exec).RunAsync(cts.Token);
        await Until(() => Task.FromResult(Api.Nodes.Find(Pc)!.IsReachable));

        await Api.Scheduler.SubmitAsync("t1", "personale", "ops.dev", Caps);
        await Api.Scheduler.TickAsync(TimeSpan.FromHours(12));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));

        // il control plane perde il nodo e rimette il task in coda: il nodo, al prossimo heartbeat, deve fermarsi
        await Api.Scheduler.NodeLostAsync(Pc);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(ScheduledTaskState.Queued, await StateOf("t1"));
        await cts.CancelAsync();
    }

    [Fact]
    public async Task Chiavi_sbagliate_mancanti_o_di_un_altro_nodo_sono_rifiutate_con_la_stessa_risposta()
    {
        var good = Api.Keys.Enroll(Pc);
        Api.Keys.Enroll("node.relay-casa");
        using var http = new HttpClient { BaseAddress = _host };

        async Task<HttpStatusCode> Register(string node, string? key)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"nodes/{node}/register") { Content = JsonContent.Create(new NodeRegisterRequest(Caps)) };
            if (key is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            return (await http.SendAsync(req)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await Register(Pc, null));
        Assert.Equal(HttpStatusCode.Unauthorized, await Register(Pc, "chiave-sbagliata"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Register("node.inesistente", good)); // non si scopre quali nodi esistono
        Assert.Equal(HttpStatusCode.Unauthorized, await Register("node.relay-casa", good));  // la chiave di un nodo non vale per un altro
        Assert.Equal(HttpStatusCode.Forbidden, await Register("node.relay-casa", Api.Keys.Enroll("node.relay-casa"))); // chiave giusta ma nodo sospeso nel manifest
        Assert.Equal(HttpStatusCode.OK, await Register(Pc, good));

        Api.Keys.Revoke(Pc);
        Assert.Equal(HttpStatusCode.Unauthorized, await Register(Pc, good));
    }

    [Fact]
    public async Task Un_nodo_non_puo_toccare_task_che_non_sono_suoi()
    {
        var key = Api.Keys.Enroll(Pc);
        await Api.Scheduler.SubmitAsync("t1", "personale", "ops.dev", Caps); // in coda, non assegnato a nessuno
        var client = new NodeAgentClient(new HttpClient { BaseAddress = _host }, Pc, key);
        Assert.Equal(CallResult.Ok, (await client.RegisterAsync(Caps, default)).Result);

        Assert.Equal(CallResult.Conflict, await client.StartedAsync("t1", default));
        Assert.Equal(CallResult.Conflict, await client.CheckpointAsync("t1", "x", default));
        Assert.Equal(CallResult.Conflict, await client.FinishedAsync("t1", true, null, default));
        Assert.Equal(CallResult.Conflict, await client.StartedAsync("task-inesistente", default));
        Assert.Equal(ScheduledTaskState.Queued, await StateOf("t1"));
    }

    [Fact]
    public async Task Un_esito_tardivo_di_un_task_gia_ripreso_dal_control_plane_e_scartato()
    {
        var key = Api.Keys.Enroll(Pc);
        var client = new NodeAgentClient(new HttpClient { BaseAddress = _host }, Pc, key);
        await client.RegisterAsync(Caps, default);
        await Api.Scheduler.SubmitAsync("t1", "personale", "ops.dev", Caps);
        await Api.Scheduler.TickAsync(TimeSpan.FromHours(12));
        Assert.Equal(CallResult.Ok, await client.StartedAsync("t1", default));

        await Api.Scheduler.NodeLostAsync(Pc);
        Assert.Equal(CallResult.Conflict, await client.FinishedAsync("t1", true, null, default));
        Assert.Equal(ScheduledTaskState.Queued, await StateOf("t1"));
    }

    [Fact]
    public async Task Gli_avvisi_dello_scheduler_arrivano_al_ceo_attraverso_il_bus_vero()
    {
        // il PC è spento e la politica è «accoda»: con SLA a zero la scadenza scatta subito
        await Api.Scheduler.SubmitAsync("t-sla", "personale", "ops.dev", Caps, null, OfflineAction.Queue, TimeSpan.Zero);
        var report = await Api.Scheduler.TickAsync(TimeSpan.FromHours(12));
        Assert.Single(report.SlaBreached);

        await new SchedulerNotifier(_parts.Bus, TimeProvider.System).NotifyAsync(report);

        var sent = await _parts.Bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1));
        var notice = Assert.Single(sent);
        Assert.Equal("system:scheduler", notice.From.ToString());
        Assert.Contains("SLA", notice.Payload.GetProperty("testo").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Il_ceo_puo_svegliare_un_nodo_solo_se_e_nei_manifest_e_ha_il_wake_on_lan()
    {
        var view = new NodeStatusView(Api);
        Assert.Contains("inviato", await view.WakeAsync(Pc), StringComparison.Ordinal);
        Assert.Contains("sconosciuto", await view.WakeAsync("node.inesistente"), StringComparison.Ordinal);
        Assert.Contains("sconosciuto o sospeso", await view.WakeAsync("node.vps"), StringComparison.Ordinal);
        var (nodes, _) = await view.GetAsync();
        Assert.Contains(nodes, n => n.Id == Pc && n.Status == "offline" && n.CanWake);
    }

    [Fact]
    public async Task Gli_endpoint_dei_nodi_hanno_un_limite_sulla_dimensione_del_corpo()
    {
        var key = Api.Keys.Enroll(Pc);
        using var http = new HttpClient { BaseAddress = _host };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"nodes/{Pc}/register") { Content = new StringContent(new string('x', 200_000), System.Text.Encoding.UTF8, "application/json") };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.SendAsync(req)).StatusCode);
    }
}
