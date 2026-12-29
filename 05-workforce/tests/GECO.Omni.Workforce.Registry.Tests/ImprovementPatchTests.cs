using GECO.Omni.Workforce.Registry;
using Xunit;

namespace GECO.Omni.Workforce.Registry.Tests;

/// <summary>Le patch di self-improvement (doc 11 §3): quattro operazioni, solo con il ✅ del CEO, sempre annullabili.</summary>
public sealed class ImprovementPatchTests : IDisposable
{
    private sealed class Audit : IWorkforceAudit
    {
        public List<WorkforceAuditEvent> Events { get; } = [];
        public ValueTask<string> AppendAsync(WorkforceAuditEvent e, CancellationToken ct = default) { Events.Add(e); return ValueTask.FromResult("e"); }
        public ValueTask<AuditVerification> VerifyAsync(string tenant, CancellationToken ct = default) => ValueTask.FromResult(new AuditVerification(true, Events.Count, null));
        public ValueTask<IReadOnlyList<RecordedAuditEvent>> GetTraceAsync(string tenant, string traceId, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<RecordedAuditEvent>>([]);
        public ValueTask<IReadOnlyList<RecordedAuditEvent>> GetRecentAsync(string tenant, int take, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<RecordedAuditEvent>>([]);
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-patch-" + Guid.NewGuid().ToString("N"));
    private readonly Audit _audit = new();
    private readonly LoadedOrganization _org;
    private readonly AgentLifecycle _life;

    public ImprovementPatchTests()
    {
        _org = OrganizationLoader.Load(RepoAgents());
        _life = new AgentLifecycle(_org.Registry, _org.Catalog, Path.Combine(_dir, "org"), _audit);
        _life.Load();
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string RepoAgents()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Workforce.slnx")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "workforce", "agents");
    }

    private static ImprovementPatch Patch(string id, string agent, params PatchOp[] ops) => new(id, "personale", agent, ops);

    private AgentManifest Manifest(string id) => _org.Registry.Manifests.Single(m => m.Tenant == "personale" && m.Id == id);

    [Fact]
    public void Le_operazioni_possibili_sono_solo_quattro_e_nessuna_tocca_budget_gerarchia_o_divieti()
    {
        Assert.Equal([PatchKind.AddInstruction, PatchKind.SetModel, PatchKind.PromoteCapability, PatchKind.DemoteCapability], Enum.GetValues<PatchKind>());
    }

    [Fact]
    public async Task Una_lezione_si_aggiunge_alle_istruzioni_la_versione_sale_e_si_puo_togliere()
    {
        var before = Manifest("ops.calendario");

        var result = await _life.ApplyPatchAsync(Patch("imp_1", "ops.calendario", new PatchOp(PatchKind.AddInstruction, "Prima di spostare una riunione controlla sempre il fuso orario degli invitati.")), LifecycleActor.CeoApproved("apr_1"));

        Assert.True(result.Ok, result.Message + string.Join("; ", result.Errors));
        var after = Manifest("ops.calendario");
        Assert.Equal(before.Versione + 1, after.Versione);
        Assert.EndsWith("- Prima di spostare una riunione controlla sempre il fuso orario degli invitati.", after.IstruzioniExtra!.Replace("\r\n", "\n"), StringComparison.Ordinal);
        Assert.Contains(_audit.Events, e => e.Type == "improvement.applied");

        var rollback = await _life.RollbackPatchAsync("imp_1", "prova", LifecycleActor.Ceo);
        Assert.True(rollback.Ok, rollback.Message);
        Assert.Equal(before.Versione, Manifest("ops.calendario").Versione);
        Assert.Equal(before.IstruzioniExtra, Manifest("ops.calendario").IstruzioniExtra);
        Assert.Contains(_audit.Events, e => e.Type == "improvement.rolledback");
    }

    [Theory]
    [InlineData("corta")]
    [InlineData("Una lezione\ncon due righe che non è ammessa")]
    [InlineData("Usa il token ghp_abcdefghijklmnopqrstuvwxyz0123456789 per accedere")]
    public async Task Lezioni_non_valide_non_si_applicano(string text)
    {
        var result = await _life.ApplyPatchAsync(Patch("imp_2", "ops.calendario", new PatchOp(PatchKind.AddInstruction, text)), LifecycleActor.CeoApproved("apr_1"));

        Assert.False(result.Ok);
        Assert.Empty(_life.Patches);
    }

    [Fact]
    public async Task Il_modello_cambia_solo_fra_quelli_ammessi()
    {
        Assert.False((await _life.ApplyPatchAsync(Patch("imp_3", "ops.calendario", new PatchOp(PatchKind.SetModel, "gpt-9")), LifecycleActor.CeoApproved("a"))).Ok);

        Assert.True((await _life.ApplyPatchAsync(Patch("imp_4", "ops.calendario", new PatchOp(PatchKind.SetModel, "haiku")), LifecycleActor.CeoApproved("a"))).Ok);
        Assert.Equal("haiku", Manifest("ops.calendario").Modello.Default);
    }

    [Fact]
    public async Task Nessuna_patch_senza_il_CEO_e_il_tentativo_e_nell_audit()
    {
        var byAgent = await _life.ApplyPatchAsync(Patch("imp_5", "ops.calendario", new PatchOp(PatchKind.SetModel, "haiku")), LifecycleActor.Agent("ops.calendario"));
        var bySystem = await _life.ApplyPatchAsync(Patch("imp_6", "ops.calendario", new PatchOp(PatchKind.SetModel, "haiku")), new LifecycleActor(LifecycleActorKind.System, "improvement.monitor"));

        Assert.False(byAgent.Ok);
        Assert.False(bySystem.Ok);
        Assert.Equal(2, _audit.Events.Count(e => e.Type == "org.denied"));
        Assert.Equal("sonnet", Manifest("ops.calendario").Modello.Default);
    }

    [Fact]
    public async Task Una_capability_si_promuove_solo_se_non_critica_se_il_responsabile_la_ha_gia_e_la_retrocessione_e_sempre_possibile()
    {
        // calendar.delete è «alta» e il responsabile (mgr.operations) la ha solo con approvazione: promuovere il figlio da solo viola ORG-4
        var childFirst = await _life.ApplyPatchAsync(Patch("imp_7", "ops.calendario", new PatchOp(PatchKind.PromoteCapability, "calendar.respond")), LifecycleActor.CeoApproved("a"));
        Assert.False(childFirst.Ok);
        Assert.Contains(childFirst.Errors, e => e.Contains("ORG-4", StringComparison.Ordinal));

        // prima il padre, poi il figlio: ogni anello con il suo ✅
        Assert.True((await _life.ApplyPatchAsync(Patch("imp_8", "dir.generale", new PatchOp(PatchKind.PromoteCapability, "calendar.respond")), LifecycleActor.CeoApproved("a"))).Ok);
        Assert.True((await _life.ApplyPatchAsync(Patch("imp_9", "mgr.operations", new PatchOp(PatchKind.PromoteCapability, "calendar.respond")), LifecycleActor.CeoApproved("a"))).Ok);
        var promoted = await _life.ApplyPatchAsync(Patch("imp_10", "ops.calendario", new PatchOp(PatchKind.PromoteCapability, "calendar.respond")), LifecycleActor.CeoApproved("a"));
        Assert.True(promoted.Ok, promoted.Message + string.Join("; ", promoted.Errors));
        Assert.Contains("calendar.respond", Manifest("ops.calendario").Permessi.Consentiti);
        Assert.DoesNotContain("calendar.respond", Manifest("ops.calendario").Permessi.Approvazione);

        // critica: mai
        var critical = await _life.ApplyPatchAsync(Patch("imp_11", "ops.dev", new PatchOp(PatchKind.PromoteCapability, "git.push")), LifecycleActor.CeoApproved("a"));
        Assert.False(critical.Ok);
        Assert.Contains(critical.Errors, e => e.Contains("critica", StringComparison.Ordinal));

        // non fra le «con approvazione»
        Assert.False((await _life.ApplyPatchAsync(Patch("imp_12", "ops.dev", new PatchOp(PatchKind.PromoteCapability, "fs.read")), LifecycleActor.CeoApproved("a"))).Ok);

        // la retrocessione è sempre possibile
        Assert.True((await _life.ApplyPatchAsync(Patch("imp_13", "ops.calendario", new PatchOp(PatchKind.DemoteCapability, "calendar.respond")), LifecycleActor.CeoApproved("a"))).Ok);
        Assert.Contains("calendar.respond", Manifest("ops.calendario").Permessi.Approvazione);
    }

    [Fact]
    public async Task Il_monitor_automatico_annulla_una_lezione_o_una_promozione_ma_non_puo_annullare_una_retrocessione()
    {
        var monitor = new LifecycleActor(LifecycleActorKind.System, "improvement.monitor");
        await _life.ApplyPatchAsync(Patch("imp_20", "ops.calendario", new PatchOp(PatchKind.AddInstruction, "Conferma sempre l'orario in forma breve prima di chiudere.")), LifecycleActor.CeoApproved("a"));
        await _life.ApplyPatchAsync(Patch("imp_21", "ops.calendario", new PatchOp(PatchKind.DemoteCapability, "calendar.create_personal")), LifecycleActor.CeoApproved("a"));

        Assert.True((await _life.RollbackPatchAsync("imp_20", "regressione", monitor)).Ok);
        var denied = await _life.RollbackPatchAsync("imp_21", "regressione", monitor);   // tornerebbe a dare più potere: lo decide solo il CEO

        Assert.False(denied.Ok);
        Assert.DoesNotContain("calendar.create_personal", Manifest("ops.calendario").Permessi.Consentiti);
        Assert.False((await _life.RollbackPatchAsync("imp_21", "x", LifecycleActor.Agent("ops.calendario"))).Ok);
        Assert.True((await _life.RollbackPatchAsync("imp_21", "il CEO ci ripensa", LifecycleActor.Ceo)).Ok);
    }

    [Fact]
    public async Task Le_patch_sopravvivono_al_riavvio_e_la_stessa_proposta_non_si_applica_due_volte()
    {
        await _life.ApplyPatchAsync(Patch("imp_30", "ops.calendario", new PatchOp(PatchKind.SetModel, "haiku"), new PatchOp(PatchKind.AddInstruction, "Rispondi sempre in modo breve e concreto.")), LifecycleActor.CeoApproved("a"));
        Assert.False((await _life.ApplyPatchAsync(Patch("imp_30", "ops.calendario", new PatchOp(PatchKind.SetModel, "opus")), LifecycleActor.CeoApproved("a"))).Ok);

        var fresh = OrganizationLoader.Load(RepoAgents());
        var life2 = new AgentLifecycle(fresh.Registry, fresh.Catalog, Path.Combine(_dir, "org"), _audit);
        life2.Load();

        var restored = fresh.Registry.Manifests.Single(m => m.Id == "ops.calendario");
        Assert.Equal("haiku", restored.Modello.Default);
        Assert.Equal(Manifest("ops.calendario").Versione, restored.Versione);
        Assert.Single(life2.Patches);
    }

    [Fact]
    public async Task Un_agente_inesistente_o_licenziato_non_si_modifica()
    {
        Assert.False((await _life.ApplyPatchAsync(Patch("imp_40", "ops.fantasma", new PatchOp(PatchKind.SetModel, "haiku")), LifecycleActor.CeoApproved("a"))).Ok);
        Assert.False((await _life.RollbackPatchAsync("imp_inesistente", "x", LifecycleActor.Ceo)).Ok);
    }

    [Fact]
    public async Task Piu_patch_sullo_stesso_agente_si_sommano_e_si_tolgono_una_per_volta()
    {
        await _life.ApplyPatchAsync(Patch("imp_50", "ops.calendario", new PatchOp(PatchKind.AddInstruction, "Lezione numero uno, scritta per bene.")), LifecycleActor.CeoApproved("a"));
        await _life.ApplyPatchAsync(Patch("imp_51", "ops.calendario", new PatchOp(PatchKind.AddInstruction, "Lezione numero due, scritta per bene.")), LifecycleActor.CeoApproved("a"));
        var baseVersion = _org.Registry.Manifests.Single(m => m.Id == "ops.calendario").Versione - 2;

        await _life.RollbackPatchAsync("imp_50", "x", LifecycleActor.Ceo);

        var m = Manifest("ops.calendario");
        Assert.Contains("Lezione numero due", m.IstruzioniExtra, StringComparison.Ordinal);
        Assert.DoesNotContain("Lezione numero uno", m.IstruzioniExtra, StringComparison.Ordinal);
        Assert.Equal(baseVersion + 1, m.Versione);
    }
}
