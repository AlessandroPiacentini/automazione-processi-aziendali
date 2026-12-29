using GECO.Omni.Workforce.Registry;
using GECO.Omni.Workforce.Scheduling;
using Xunit;

namespace GECO.Omni.Workforce.Scheduling.Tests;

public sealed class SchedulingTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 17, 10, 0, 0, TimeSpan.Zero);

    private static NodeManifest Node(string id, bool always = false, string caps = "claude-code, repo:acme", int sessions = 2, int browser = 1, string tenants = "personale, acme", string? wol = null, string quiet = "[]", string state = "attivo")
    {
        var wolLine = wol is null ? string.Empty : "wake_on_lan: { mac: \"" + wol + "\", via: node.vps }";
        var yaml = string.Join("\n",
            "apiVersion: workforce.geco/v1",
            "kind: Node",
            "id: " + id,
            "tipo: workstation",
            "os: windows",
            "sempre_acceso: " + (always ? "true" : "false"),
            wolLine,
            "capacita: [" + caps + "]",
            "limiti: { sessioni_parallele: " + sessions + ", sessioni_browser_parallele: " + browser + " }",
            "finestre: { non_disturbare: " + quiet + " }",
            "tenant_ammessi: [" + tenants + "]",
            "stato: " + state);
        var r = NodeManifestParser.Parse(yaml);
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return r.Manifest!;
    }

    private static PlacementRequest Req(string tenant = "acme", string[]? req = null, OfflineAction off = OfflineAction.WakeOrQueue, bool urgent = false, bool isLong = false, string[]? pref = null) =>
        new("ops.dev", tenant, req ?? ["claude-code"], pref ?? [], off, null, isLong, urgent);

    private static NodeRegistry Online(params NodeManifest[] nodes)
    {
        var reg = new NodeRegistry(nodes);
        foreach (var n in nodes.Where(n => n.IsActive))
            reg.Register(n.Id, n.Capacita, T0);
        return reg;
    }

    [Fact]
    public void Manifest_non_valido_e_rifiutato()
    {
        Assert.False(NodeManifestParser.Parse("id: x").IsValid);
        Assert.False(NodeManifestParser.Parse("[]").IsValid);
        var always = string.Join("\n",
            "apiVersion: workforce.geco/v1", "kind: Node", "id: node.a", "tipo: server", "os: linux", "sempre_acceso: true",
            "wake_on_lan: { mac: \"AA:BB:CC:DD:EE:FF\", via: node.b }",
            "capacita: [claude-code]", "limiti: { sessioni_parallele: 1 }", "tenant_ammessi: [personale]", "stato: attivo");
        Assert.Contains(NodeManifestParser.Parse(always).Errors, e => e.Contains("sempre acceso", StringComparison.Ordinal));
    }

    [Fact]
    public void Un_nodo_non_previsto_dal_manifest_non_si_registra()
    {
        var reg = Online(Node("node.a"));
        Assert.False(reg.Register("node.intruso", ["claude-code"], T0));
        Assert.False(reg.Heartbeat("node.intruso", T0));
    }

    [Fact]
    public void Un_nodo_sospeso_nel_manifest_non_si_registra_e_non_riceve_task()
    {
        var reg = new NodeRegistry([Node("node.a", state: "sospeso")]);
        Assert.False(reg.Register("node.a", ["claude-code"], T0));
        Assert.IsType<Unplaceable>(PlacementPlanner.Decide(Req(), reg.Snapshot(), TimeSpan.FromHours(12)));
    }

    [Fact]
    public void Tre_heartbeat_persi_mettono_offline_e_liberano_gli_slot()
    {
        var reg = Online(Node("node.a"));
        Assert.True(reg.TryReserve("node.a", false));
        Assert.Empty(reg.Sweep(T0.AddSeconds(60)));
        Assert.Single(reg.Sweep(T0.AddSeconds(90)));
        var n = reg.Find("node.a")!;
        Assert.Equal(NodeStatus.Offline, n.Status);
        Assert.Equal(0, n.ActiveSessions);
        Assert.False(reg.TryReserve("node.a", false));
    }

    [Fact]
    public void Gli_slot_non_si_possono_prenotare_oltre_il_limite()
    {
        var reg = Online(Node("node.a", sessions: 2));
        Assert.True(reg.TryReserve("node.a", false));
        Assert.True(reg.TryReserve("node.a", false));
        Assert.False(reg.TryReserve("node.a", false));
        Assert.Equal(NodeStatus.Busy, reg.Find("node.a")!.Status);
        reg.Release("node.a", false);
        Assert.Equal(NodeStatus.Online, reg.Find("node.a")!.Status);
    }

    [Fact]
    public void Prenotazioni_concorrenti_non_superano_il_limite()
    {
        var reg = Online(Node("node.a", sessions: 3));
        var ok = 0;
        Parallel.For(0, 50, _ => { if (reg.TryReserve("node.a", false)) Interlocked.Increment(ref ok); });
        Assert.Equal(3, ok);
    }

    [Fact]
    public void Un_nodo_in_drain_non_riceve_task_nuovi()
    {
        var reg = Online(Node("node.a"));
        reg.Drain("node.a");
        Assert.False(reg.TryReserve("node.a", false));
        Assert.IsType<QueueTask>(PlacementPlanner.Decide(Req(), reg.Snapshot(), TimeSpan.FromHours(12)));
        reg.Undrain("node.a");
        Assert.IsType<AssignTo>(PlacementPlanner.Decide(Req(), reg.Snapshot(), TimeSpan.FromHours(12)));
    }

    [Fact]
    public void Il_tenant_non_ammesso_non_vede_il_nodo()
    {
        var reg = Online(Node("node.a", tenants: "personale"));
        Assert.IsType<Unplaceable>(PlacementPlanner.Decide(Req(tenant: "acme"), reg.Snapshot(), TimeSpan.FromHours(12)));
    }

    [Fact]
    public void Una_capacita_dichiarata_ma_non_rilevata_non_vale()
    {
        var reg = new NodeRegistry([Node("node.a", caps: "claude-code, ffmpeg")]);
        reg.Register("node.a", ["claude-code"], T0);
        Assert.IsType<Unplaceable>(PlacementPlanner.Decide(Req(req: ["ffmpeg"]), reg.Snapshot(), TimeSpan.FromHours(12)));
    }

    [Fact]
    public void Sceglie_preferenza_poi_carico_poi_sempre_acceso_per_i_task_lunghi()
    {
        var reg = Online(Node("node.a"), Node("node.b"), Node("node.c", always: true));
        Assert.Equal("node.b", ((AssignTo)PlacementPlanner.Decide(Req(pref: ["node.b"]), reg.Snapshot(), default)).NodeId);
        reg.TryReserve("node.a", false);
        Assert.Equal("node.b", ((AssignTo)PlacementPlanner.Decide(Req(), reg.Snapshot(), default)).NodeId);
        Assert.Equal("node.c", ((AssignTo)PlacementPlanner.Decide(Req(isLong: true), reg.Snapshot(), default)).NodeId);
    }

    [Fact]
    public void Il_browser_e_un_lock_per_nodo()
    {
        var reg = Online(Node("node.a", caps: "claude-code, chrome:profilo", sessions: 3, browser: 1));
        var req = Req(req: ["chrome:profilo"]);
        Assert.IsType<AssignTo>(PlacementPlanner.Decide(req, reg.Snapshot(), default));
        Assert.True(reg.TryReserve("node.a", true));
        Assert.False(reg.TryReserve("node.a", true));
        Assert.IsType<QueueTask>(PlacementPlanner.Decide(req, reg.Snapshot(), default));
        Assert.IsType<AssignTo>(PlacementPlanner.Decide(Req(), reg.Snapshot(), default));
    }

    [Fact]
    public void Nodo_spento_con_wol_e_nodo_via_online_viene_svegliato()
    {
        var reg = new NodeRegistry([Node("node.pc", wol: "AA:BB:CC:DD:EE:01"), Node("node.vps", always: true, caps: "claude-code")]);
        reg.Register("node.vps", ["claude-code"], T0);
        var d = Assert.IsType<WakeNode>(PlacementPlanner.Decide(Req(req: ["repo:acme"]), reg.Snapshot(), TimeSpan.FromHours(12)));
        Assert.Equal(("node.pc", "node.vps"), (d.NodeId, d.ViaNodeId));
    }

    [Fact]
    public void Niente_wol_se_il_nodo_via_e_offline_o_in_fascia_di_silenzio_salvo_urgenza()
    {
        var reg = new NodeRegistry([Node("node.pc", wol: "AA:BB:CC:DD:EE:01", quiet: "[\"00:00-07:00\"]"), Node("node.vps", always: true, caps: "claude-code")]);
        var r = Req(req: ["repo:acme"]);
        Assert.IsType<QueueTask>(PlacementPlanner.Decide(r, reg.Snapshot(), TimeSpan.FromHours(12)));
        reg.Register("node.vps", ["claude-code"], T0);
        Assert.IsType<QueueTask>(PlacementPlanner.Decide(r, reg.Snapshot(), TimeSpan.FromHours(3)));
        Assert.IsType<WakeNode>(PlacementPlanner.Decide(Req(req: ["repo:acme"], urgent: true), reg.Snapshot(), TimeSpan.FromHours(3)));
    }

    [Fact]
    public void Se_offline_queue_non_sveglia_e_ask_ceo_chiede()
    {
        var reg = new NodeRegistry([Node("node.pc", wol: "AA:BB:CC:DD:EE:01"), Node("node.vps", always: true, caps: "claude-code")]);
        reg.Register("node.vps", ["claude-code"], T0);
        var snap = reg.Snapshot();
        Assert.IsType<QueueTask>(PlacementPlanner.Decide(Req(req: ["repo:acme"], off: OfflineAction.Queue), snap, TimeSpan.FromHours(12)));
        Assert.Equal(["node.pc"], Assert.IsType<AskCeoToWake>(PlacementPlanner.Decide(Req(req: ["repo:acme"], off: OfflineAction.AskCeo), snap, TimeSpan.FromHours(12))).CandidateNodes);
    }

    [Fact]
    public void I_manifest_reali_dei_nodi_sono_validi_e_il_mac_non_e_un_segnaposto()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "workforce", "nodes")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var nodes = Directory.GetFiles(Path.Combine(dir.FullName, "workforce", "nodes"), "*.node.yaml")
            .Select(f => NodeManifestParser.Parse(File.ReadAllText(f))).ToList();
        Assert.NotEmpty(nodes);
        Assert.All(nodes, n => Assert.True(n.IsValid, string.Join("; ", n.Errors)));
        var pc = nodes.Select(n => n.Manifest!).Single(n => n.Id == "node.pc-fisso");
        Assert.DoesNotContain(MagicPacket.Build(pc.WakeOnLan!.Mac).AsSpan(6, 6).ToArray(), new[] { (byte)0xFF });
        Assert.Equal(nodes.Count, nodes.Select(n => n.Manifest!.Id).Distinct().Count());
    }

    [Fact]
    public void Le_chiavi_dei_nodi_si_conservano_solo_come_hash_e_non_valgono_per_altri_nodi()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wf-keys-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new NodeKeyStore(dir);
            var key = store.Enroll("node.a");
            Assert.Equal(64, key.Length);
            Assert.DoesNotContain(key, File.ReadAllText(Path.Combine(dir, "node.a.key")), StringComparison.Ordinal);
            Assert.True(store.Authenticate("node.a", key));
            Assert.False(store.Authenticate("node.a", key + "0"));
            Assert.False(store.Authenticate("node.a", null));
            Assert.False(store.Authenticate("node.a", ""));
            Assert.False(store.Authenticate("node.b", key));
            Assert.False(store.Authenticate("node.../../x", key)); // niente percorsi
            Assert.Throws<ArgumentException>(() => store.Enroll("node.a/../x"));
            var second = store.Enroll("node.a"); // una nuova chiave sostituisce la vecchia
            Assert.False(store.Authenticate("node.a", key));
            Assert.True(store.Authenticate("node.a", second));
            store.Revoke("node.a");
            Assert.False(store.Authenticate("node.a", second));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void Un_nodo_dato_per_caduto_non_puo_mandare_heartbeat_ma_deve_ri_registrarsi()
    {
        var reg = Online(Node("node.a"));
        reg.Sweep(T0.AddSeconds(100));
        Assert.False(reg.Heartbeat("node.a", T0.AddSeconds(101)));
        Assert.True(reg.Register("node.a", ["claude-code"], T0.AddSeconds(102)));
        Assert.True(reg.Heartbeat("node.a", T0.AddSeconds(103)));
    }

    [Fact]
    public void Fascia_di_silenzio_a_cavallo_della_mezzanotte()
    {
        var n = Node("node.a", quiet: "[\"22:00-06:00\"]");
        Assert.True(n.IsQuiet(TimeSpan.FromHours(23)));
        Assert.True(n.IsQuiet(TimeSpan.FromHours(2)));
        Assert.False(n.IsQuiet(TimeSpan.FromHours(12)));
    }

    [Fact]
    public void Lease_rispetta_la_capacita_scade_e_si_rinnova()
    {
        var t = new LeaseTable();
        var ttl = TimeSpan.FromMinutes(3);
        Assert.NotNull(t.TryAcquire("browser:n:p", 1, "task1", ttl, T0));
        Assert.Null(t.TryAcquire("browser:n:p", 1, "task2", ttl, T0.AddMinutes(1)));
        Assert.True(t.Renew("browser:n:p", "task1", ttl, T0.AddMinutes(2)));
        Assert.Null(t.TryAcquire("browser:n:p", 1, "task2", ttl, T0.AddMinutes(4)));
        Assert.NotNull(t.TryAcquire("browser:n:p", 1, "task2", ttl, T0.AddMinutes(6)));
        Assert.False(t.Renew("browser:n:p", "task1", ttl, T0.AddMinutes(6)));
    }

    [Fact]
    public void Lease_rilascio_e_expire()
    {
        var t = new LeaseTable();
        t.TryAcquire("gpu", 1, "a", TimeSpan.FromMinutes(1), T0);
        t.TryAcquire("browser", 1, "a", TimeSpan.FromMinutes(5), T0);
        Assert.Single(t.ExpireDue(T0.AddMinutes(2)));
        Assert.Equal(1, t.ReleaseAll("a"));
        Assert.Empty(t.Holders("browser", T0));
    }

    [Fact]
    public void Pacchetto_magico_ben_formato_e_mac_invalidi_rifiutati()
    {
        var p = MagicPacket.Build("AA:BB:CC:DD:EE:01");
        Assert.Equal(102, p.Length);
        Assert.All(p.Take(6), b => Assert.Equal(0xFF, b));
        for (var i = 0; i < 16; i++)
            Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0x01 }, p.Skip(6 + i * 6).Take(6).ToArray());
        Assert.Throws<ArgumentException>(() => MagicPacket.Build("AA:BB:CC"));
        Assert.Throws<ArgumentException>(() => MagicPacket.Build("ZZ:BB:CC:DD:EE:01"));
    }

    [Fact]
    public async Task Un_mac_segnaposto_non_invia_nulla()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await new UdpWakeSender().SendAsync("00:00:00:00:00:00", null));
    }
}
