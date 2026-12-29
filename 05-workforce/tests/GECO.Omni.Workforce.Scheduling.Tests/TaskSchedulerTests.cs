using GECO.Omni.Workforce.Registry;
using GECO.Omni.Workforce.Storage.Sqlite;
using Xunit;

namespace GECO.Omni.Workforce.Scheduling.Tests;

public sealed class TaskSchedulerTests : IDisposable
{
    private sealed class Clock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class Wake : IWakeSender
    {
        public List<string> Sent { get; } = [];
        public bool Fail { get; set; }
        public ValueTask SendAsync(string mac, string? broadcast, string? viaNodeId = null, CancellationToken ct = default)
        {
            if (Fail) throw new InvalidOperationException("rete giù");
            Sent.Add(mac);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Audit : IWorkforceAudit
    {
        public List<WorkforceAuditEvent> Events { get; } = [];
        public ValueTask<string> AppendAsync(WorkforceAuditEvent e, CancellationToken ct = default) { Events.Add(e); return ValueTask.FromResult("e"); }
        public ValueTask<AuditVerification> VerifyAsync(string tenant, CancellationToken ct = default) => ValueTask.FromResult(new AuditVerification(true, Events.Count, null));
        public ValueTask<IReadOnlyList<RecordedAuditEvent>> GetTraceAsync(string tenant, string traceId, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<RecordedAuditEvent>>([]);
        public ValueTask<IReadOnlyList<RecordedAuditEvent>> GetRecentAsync(string tenant, int take, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<RecordedAuditEvent>>([]);
    }

    private static readonly DateTimeOffset T0 = new(2026, 11, 17, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Noon = TimeSpan.FromHours(12);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-sched-" + Guid.NewGuid().ToString("N"));
    private readonly Clock _clock = new(T0);
    private readonly Wake _wake = new();
    private readonly Audit _audit = new();
    private readonly SqliteTaskStore _store;
    private readonly NodeRegistry _nodes;
    private readonly LeaseTable _leases = new();
    private readonly TaskScheduler _sched;

    public TaskSchedulerTests()
    {
        Directory.CreateDirectory(_dir);
        _store = new SqliteTaskStore(Path.Combine(_dir, "tasks.db"));
        _nodes = new NodeRegistry([Manifest("node.pc", "wake_on_lan: { mac: \"02:00:00:00:00:01\", via: node.relay }", "claude-code, repo:acme, chrome:p", false), Manifest("node.relay", "", "claude-code", true)]);
        _sched = new TaskScheduler(_store, _nodes, _leases, _wake, _audit, _clock);
    }

    public void Dispose()
    {
        _store.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static NodeManifest Manifest(string id, string wol, string caps, bool always)
    {
        var yaml = string.Join("\n", "apiVersion: workforce.geco/v1", "kind: Node", "id: " + id, "tipo: workstation", "os: windows", "sempre_acceso: " + (always ? "true" : "false"), wol,
            "capacita: [" + caps + "]", "limiti: { sessioni_parallele: 2, sessioni_browser_parallele: 1 }", "tenant_ammessi: [acme, personale]", "stato: attivo");
        var r = NodeManifestParser.Parse(yaml);
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return r.Manifest!;
    }

    private void Up(string id) => _nodes.Register(id, _nodes.Find(id)!.Manifest.Capacita, _clock.GetUtcNow());

    private ValueTask<ScheduledTask> Submit(string id, string[]? req = null, OfflineAction off = OfflineAction.WakeOrQueue, TimeSpan? sla = null, bool urgent = false) =>
        _sched.SubmitAsync(id, "acme", "ops.dev", req ?? ["claude-code", "repo:acme"], null, off, sla, false, urgent);

    private async Task<ScheduledTask> Reload(string id) => (await _store.GetAsync(id))!;

    [Fact]
    public async Task Con_il_PC_spento_il_task_e_accodato_il_PC_svegliato_e_il_task_completato()
    {
        Up("node.relay");
        await Submit("t1");
        var r1 = await _sched.TickAsync(Noon);
        Assert.Equal(["node.pc"], r1.WokenNodes);
        Assert.Equal(["02:00:00:00:00:01"], _wake.Sent);
        Assert.Equal(ScheduledTaskState.Waking, (await Reload("t1")).State);

        _clock.Advance(TimeSpan.FromSeconds(40));
        Up("node.pc");
        var r2 = await _sched.TickAsync(Noon);
        Assert.Equal("node.pc", Assert.Single(r2.Assigned).NodeId);

        await _sched.StartedAsync("t1");
        await _sched.FinishedAsync("t1", true);
        Assert.Equal(ScheduledTaskState.Completed, (await Reload("t1")).State);
        Assert.Equal(0, _nodes.Find("node.pc")!.ActiveSessions);
        Assert.Contains(_audit.Events, e => e.Type == "node.wake");
        Assert.Contains(_audit.Events, e => e.Type == AuditEventTypes.TaskCompleted);
    }

    [Fact]
    public async Task Caduta_di_un_nodo_a_meta_task_requeue_dal_checkpoint_e_audit()
    {
        Up("node.pc");
        await Submit("t1");
        await _sched.TickAsync(Noon);
        await _sched.StartedAsync("t1");
        await _sched.CheckpointAsync("t1", "session=abc;step=3");

        _clock.Advance(TimeSpan.FromSeconds(100)); // tre heartbeat persi
        var report = await _sched.TickAsync(Noon);

        var requeued = Assert.Single(report.Requeued);
        Assert.Equal(ScheduledTaskState.Queued, requeued.State);
        Assert.Null(requeued.NodeId);
        Assert.Equal("session=abc;step=3", requeued.Checkpoint);
        Assert.Contains(_audit.Events, e => e.Type == "task.interrupted" && e.SubjectId == "t1");
        Assert.Contains(_audit.Events, e => e.Type == "task.requeued" && e.SubjectId == "t1");

        Up("node.pc");
        var again = await _sched.TickAsync(Noon);
        var task = Assert.Single(again.Assigned);
        Assert.Equal(2, task.Attempts);
        Assert.Equal("session=abc;step=3", task.Checkpoint);
    }

    [Fact]
    public async Task Un_task_che_perde_sempre_il_nodo_fallisce_dopo_i_tentativi_massimi()
    {
        Up("node.pc");
        await Submit("t1");
        for (var i = 0; i < TaskScheduler.MaxAttempts; i++)
        {
            await _sched.TickAsync(Noon);
            await _sched.NodeLostAsync("node.pc");
            Up("node.pc");
        }
        var t = await Reload("t1");
        Assert.Equal(ScheduledTaskState.Failed, t.State);
        Assert.Contains(_audit.Events, e => e.Type == AuditEventTypes.TaskFailed);
    }

    [Fact]
    public async Task Scadenza_SLA_segnalata_una_sola_volta()
    {
        await Submit("t1", off: OfflineAction.Queue, sla: TimeSpan.FromMinutes(30));
        Up("node.relay");
        Assert.Empty((await _sched.TickAsync(Noon)).SlaBreached);
        _clock.Advance(TimeSpan.FromMinutes(31));
        Up("node.relay");
        Assert.Single((await _sched.TickAsync(Noon)).SlaBreached);
        _clock.Advance(TimeSpan.FromMinutes(5));
        Up("node.relay");
        Assert.Empty((await _sched.TickAsync(Noon)).SlaBreached);
        Assert.Single(_audit.Events, e => e.Type == "task.sla_breached");
    }

    [Fact]
    public async Task Task_che_nessun_nodo_potra_mai_eseguire_fallisce_subito()
    {
        Up("node.pc");
        await Submit("t1", req: ["gpu:h100"]);
        Assert.Single((await _sched.TickAsync(Noon)).Failed);
        Assert.Equal(ScheduledTaskState.Failed, (await Reload("t1")).State);
    }

    [Fact]
    public async Task Risveglio_scaduto_ritenta_poi_si_accoda_senza_altri_risvegli()
    {
        Up("node.relay");
        await Submit("t1");
        for (var i = 0; i < 4; i++)
        {
            await _sched.TickAsync(Noon);
            _clock.Advance(TaskScheduler.WakeTimeout + TimeSpan.FromSeconds(1));
            Up("node.relay");
        }
        Assert.Equal(TaskScheduler.MaxWakeAttempts, _wake.Sent.Count);
        Assert.Equal(ScheduledTaskState.Queued, (await Reload("t1")).State);
    }

    [Fact]
    public async Task Wake_on_LAN_che_non_parte_non_blocca_il_task_in_stato_waking()
    {
        Up("node.relay");
        _wake.Fail = true;
        await Submit("t1");
        var r = await _sched.TickAsync(Noon);
        Assert.Empty(r.WokenNodes);
        Assert.Equal(ScheduledTaskState.Queued, (await Reload("t1")).State);
    }

    [Fact]
    public async Task Ask_ceo_chiede_una_volta_sola()
    {
        Up("node.relay");
        await Submit("t1", off: OfflineAction.AskCeo);
        var r1 = await _sched.TickAsync(Noon);
        Assert.Equal(["node.pc"], Assert.Single(r1.AskCeo).Candidates);
        Assert.Empty((await _sched.TickAsync(Noon)).AskCeo);
        Assert.Empty(_wake.Sent);
    }

    [Fact]
    public async Task Il_lock_del_browser_impedisce_due_sessioni_e_si_libera_a_fine_task()
    {
        Up("node.pc");
        await Submit("a", req: ["claude-code", "chrome:p"]);
        await Submit("b", req: ["claude-code", "chrome:p"]);
        var r = await _sched.TickAsync(Noon);
        Assert.Equal("a", Assert.Single(r.Assigned).Id);
        Assert.Equal(ScheduledTaskState.Queued, (await Reload("b")).State);

        await _sched.FinishedAsync("a", true);
        Assert.Equal("b", Assert.Single((await _sched.TickAsync(Noon)).Assigned).Id);
    }

    [Fact]
    public async Task Un_lease_del_browser_non_rinnovato_scade_e_libera_la_risorsa()
    {
        Up("node.pc");
        await Submit("a", req: ["claude-code", "chrome:p"]);
        await _sched.TickAsync(Noon);
        Assert.Single(_leases.Holders("browser:node.pc:p", _clock.GetUtcNow()));
        _clock.Advance(TaskScheduler.LeaseTtl + TimeSpan.FromSeconds(1));
        Assert.Empty(_leases.Holders("browser:node.pc:p", _clock.GetUtcNow()));
    }

    [Fact]
    public async Task Dopo_il_riavvio_i_task_assegnati_tornano_in_coda_e_quelli_in_coda_restano()
    {
        Up("node.pc");
        await Submit("running");
        await Submit("queued", req: ["gpu:h100"]);
        await _sched.TickAsync(Noon);
        await _sched.StartedAsync("running");

        // nuovo processo: stesso database, stato dei nodi vuoto
        var restarted = new TaskScheduler(_store, new NodeRegistry([Manifest("node.pc", "", "claude-code, repo:acme", false)]), new LeaseTable(), _wake, _audit, _clock);
        var recovered = await restarted.RecoverAsync();
        Assert.Equal(["running"], recovered.Select(t => t.Id));
        Assert.Equal(ScheduledTaskState.Queued, (await Reload("running")).State);
    }

    [Fact]
    public async Task Un_id_gia_presente_non_duplica_il_task()
    {
        var a = await Submit("t1");
        _clock.Advance(TimeSpan.FromHours(1));
        var b = await Submit("t1");
        Assert.Equal(a.EnqueuedAt, b.EnqueuedAt);
        Assert.Single(_audit.Events, e => e.Type == "task.queued");
    }

    [Fact]
    public async Task Un_task_annullato_libera_lo_slot_e_non_riparte()
    {
        Up("node.pc");
        await Submit("t1");
        await _sched.TickAsync(Noon);
        await _sched.CancelAsync("t1");
        Assert.Equal(0, _nodes.Find("node.pc")!.ActiveSessions);
        Assert.Empty((await _sched.TickAsync(Noon)).Assigned);
        await _sched.FinishedAsync("t1", true); // un esito tardivo non riporta in vita un task chiuso
        Assert.Equal(ScheduledTaskState.Cancelled, (await Reload("t1")).State);
    }
}
