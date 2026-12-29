using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using GECO.Omni.Workforce.ControlPlane;
using GECO.Omni.Workforce.Orchestration;
using GECO.Omni.Workforce.Scheduling;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>Lo Scheduler vero collegato al Runner vero nel control plane (<c>UseScheduler</c>): un task passa da coda, assegnazione al nodo locale, esecuzione e chiusura.</summary>
public sealed class SchedulerGateEndToEndTests : IAsyncLifetime
{
    private const string LocalNode = "node.pc-fisso";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-gate-" + Guid.NewGuid().ToString("N"));
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 11, 17, 10, 0, 0, TimeSpan.Zero));
    private FakeTelegram _tg = null!;
    private WebApplication _app = null!;
    private ControlPlaneParts _parts = null!;
    private HttpAgentRuntime _runtime = null!;
    private string[] _capabilities = ["claude-code", "repo:progetti-personali", "connettore:google-calendar"];

    private sealed class NoWake : IWakeSender
    {
        public ValueTask SendAsync(string mac, string? broadcast, string? viaNodeId = null, CancellationToken ct = default) => ValueTask.CompletedTask;
    }

    public async Task InitializeAsync()
    {
        _tg = await FakeTelegram.StartAsync();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "relay.exe"), "x");
        File.WriteAllText(Path.Combine(_dir, "bus.exe"), "x");
        int port;
        using (var l = new TcpListener(IPAddress.Loopback, 0)) { l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; }
        var host = new Uri($"http://127.0.0.1:{port}");
        _runtime = new HttpAgentRuntime(host);
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "data"),
            Listen = host.AbsoluteUri,
            HookRelayPath = Path.Combine(_dir, "relay.exe"),
            McpBusPath = Path.Combine(_dir, "bus.exe"),
            Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = 1, ApiBase = _tg.BaseAddress.AbsoluteUri },
            Claude = new ClaudeSettings { Path = Path.Combine(_dir, "claude-che-non-esiste.exe"), UseClassifier = false },
            McpServers = new Dictionary<string, McpServerSettings> { ["geco-calendar"] = new() { Command = "C:/geco/calendar.exe" } },
            UseScheduler = true,
            LocalNode = new LocalNodeSettings { Id = LocalNode, Capabilities = [.. _capabilities] },
        };
        _app = ControlPlaneApp.Build(settings, new ControlPlaneOverrides { Runtime = _runtime, DisableBackgroundLoops = true, SkipClaudeCheck = true, Time = _clock, WakeSender = new NoWake() });
        _parts = _app.Services.GetRequiredService<ControlPlaneParts>();
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        await _tg.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private async Task<string> QueueTask(string agent = "ops.calendario")
    {
        var id = Ids.New("msg");
        var message = new BusMessage(id, Ids.New("trc"), Ids.New("spn"), null, Ids.New("thr"), "personale", BusAddress.User, BusAddress.Agent(agent), MessageType.Task, NotificationPriority.Normal,
            TrustLevel.Internal, JsonSerializer.SerializeToElement(new { testo = "Leggi l'agenda" }), null, null, null, _clock.GetUtcNow());
        Assert.True((await _parts.Bus.PublishAsync(message)).Accepted);
        return id;
    }

    private void NodeUp(params string[] capabilities) => _parts.Nodes.Nodes.Register(LocalNode, capabilities.Length > 0 ? capabilities : _capabilities, _clock.GetUtcNow());

    private async Task<ScheduledTaskState> State(string id) => (await _parts.Nodes.Scheduler.GetTaskAsync(id))!.State;

    [Fact]
    public async Task Un_task_con_il_nodo_locale_acceso_viene_assegnato_eseguito_e_chiuso_nello_scheduler()
    {
        NodeUp();
        _runtime.Script = async t => Assert.True((await t.Bus("complete_task", """{"esito":"Fatto","motivazione":"Agenda letta come richiesto"}""")).Ok);
        var id = await QueueTask();

        await _parts.Runner.RunOnceAsync();

        Assert.Single(_runtime.Requests);
        Assert.Equal(ScheduledTaskState.Completed, await State(id));
        Assert.Equal(0, _parts.Nodes.Nodes.Find(LocalNode)!.ActiveSessions); // lo slot è libero
        var events = await _parts.Audit.GetRecentAsync("personale", 50);
        Assert.Contains(events, e => e.Event.Type == "task.queued" && e.Event.SubjectId == id);
        Assert.Contains(events, e => e.Event.Type == AuditEventTypes.TaskAssigned && e.Event.SubjectId == id && e.Event.Actor == "system:scheduler");
        Assert.Contains(events, e => e.Event.Type == AuditEventTypes.TaskCompleted && e.Event.SubjectId == id);
    }

    [Fact]
    public async Task Con_il_nodo_spento_il_task_aspetta_sul_bus_e_parte_quando_il_nodo_si_registra()
    {
        _runtime.Script = async t => await t.Bus("complete_task", """{"esito":"Fatto","motivazione":"Agenda letta come richiesto"}""");
        var id = await QueueTask();

        await _parts.Runner.RunOnceAsync();
        Assert.Empty(_runtime.Requests);                                   // nessun turno: nessun nodo online
        Assert.Equal(ScheduledTaskState.Queued, await State(id));

        NodeUp();
        _clock.Advance(TimeSpan.FromSeconds(6));
        await _parts.Runner.RunOnceAsync();                                // il messaggio non si è perso

        Assert.Single(_runtime.Requests);
        Assert.Equal(ScheduledTaskState.Completed, await State(id));
    }

    [Fact]
    public async Task Un_task_che_nessun_nodo_puo_eseguire_fallisce_con_un_avviso_al_ceo_invece_di_restare_in_coda()
    {
        NodeUp("claude-code"); // manca il connettore del calendario richiesto da ops.calendario
        var id = await QueueTask();

        await _parts.Runner.RunOnceAsync();
        await _parts.Pump.PumpOnceAsync();

        Assert.Empty(_runtime.Requests);
        Assert.Equal(ScheduledTaskState.Failed, await State(id));
        Assert.Contains(_tg.Texts, t => t.Contains("non sono riuscito a portarlo a termine", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Due_task_su_un_nodo_con_slot_limitati_non_superano_il_limite_e_il_secondo_aspetta()
    {
        // ops.calendario: due task consecutivi; il nodo ha 3 sessioni, quindi il limite qui è quello del Runner (un turno per agente). Il secondo parte dopo il primo.
        NodeUp();
        var order = new List<string>();
        _runtime.Script = async t =>
        {
            order.Add("turno");
            await t.Bus("complete_task", """{"esito":"Fatto","motivazione":"Agenda letta come richiesto"}""");
        };
        var first = await QueueTask();
        var second = await QueueTask();

        await _parts.Runner.RunOnceAsync();

        Assert.Equal(2, order.Count);
        Assert.Equal(ScheduledTaskState.Completed, await State(first));
        Assert.Equal(ScheduledTaskState.Completed, await State(second));
        Assert.Equal(0, _parts.Nodes.Nodes.Find(LocalNode)!.ActiveSessions);
    }

    [Fact]
    public async Task L_avvio_con_un_nodo_locale_inesistente_e_un_errore_chiaro()
    {
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "data2"),
            Listen = "http://127.0.0.1:5198",
            Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = 1, ApiBase = _tg.BaseAddress.AbsoluteUri },
            UseScheduler = true,
            LocalNode = new LocalNodeSettings { Id = "node.non-esiste" },
        };
        var ex = Assert.Throws<ControlPlaneStartupException>(() => ControlPlaneApp.Build(settings, new ControlPlaneOverrides { SkipClaudeCheck = true }));
        Assert.Contains(ex.Errors, e => e.Contains("node.non-esiste", StringComparison.Ordinal));
    }
}
