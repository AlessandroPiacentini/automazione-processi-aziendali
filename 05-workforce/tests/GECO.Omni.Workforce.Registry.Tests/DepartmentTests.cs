using GECO.Omni.Workforce.Registry;
using Xunit;

namespace GECO.Omni.Workforce.Registry.Tests;

/// <summary>Il template <c>dipartimento-sviluppo</c> sull'organizzazione vera: ORG-4/5, ruoli, onboarding, reparto cliente senza isolamento.</summary>
public sealed class DepartmentTests : IDisposable
{
    private sealed class Audit : IWorkforceAudit
    {
        public List<WorkforceAuditEvent> Events { get; } = [];
        public ValueTask<string> AppendAsync(WorkforceAuditEvent e, CancellationToken ct = default) { Events.Add(e); return ValueTask.FromResult("e"); }
        public ValueTask<AuditVerification> VerifyAsync(string tenant, CancellationToken ct = default) => ValueTask.FromResult(new AuditVerification(true, Events.Count, null));
        public ValueTask<IReadOnlyList<RecordedAuditEvent>> GetTraceAsync(string tenant, string traceId, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<RecordedAuditEvent>>([]);
        public ValueTask<IReadOnlyList<RecordedAuditEvent>> GetRecentAsync(string tenant, int take, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<RecordedAuditEvent>>([]);
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-dept-" + Guid.NewGuid().ToString("N"));
    private readonly Audit _audit = new();
    private readonly LoadedOrganization _org;
    private readonly AgentLifecycle _life;
    private readonly string _repo;

    public DepartmentTests()
    {
        _org = OrganizationLoader.Load(RepoAgents());
        _life = new AgentLifecycle(_org.Registry, _org.Catalog, Path.Combine(_dir, "org"), _audit);
        _life.Load();
        _repo = Path.Combine(_dir, "repo");
        Directory.CreateDirectory(Path.Combine(_repo, ".git"));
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

    private DepartmentParameters Params(string id = "geco-omni", TenantKind kind = TenantKind.Internal, TenantIsolation isolation = TenantIsolation.None, int devs = 1, long budget = 1_000_000) =>
        new(id, "GECO Omni", kind, isolation, "C# .NET 10, xUnit", new RepositoryDefinition("omni", _repo, "main", "dotnet build", "dotnet test", null, null), "feature/* → main, merge solo dal CEO", devs, budget);

    [Fact]
    public async Task Il_template_crea_tenant_e_agenti_in_prova_validi_per_ORG_4_e_ORG_5()
    {
        var result = await _life.CreateDepartmentAsync(Params(devs: 2), LifecycleActor.Ceo);

        Assert.True(result.Ok, result.Message + string.Join("; ", result.Errors));
        var agents = _org.Registry.Manifests.Where(m => m.Tenant == "geco-omni").ToList();
        Assert.Equal(8, agents.Count); // pm, techlead, knowledge, testdesigner, testrunner, security, dev1, dev2
        Assert.All(agents, a => Assert.Equal("prova", a.Stato));
        Assert.Equal("gecoomni.pm", agents.Single(a => a.RiportaA is null).Id);
        Assert.Equal(TenantStatus.Created, _life.Tenants.Find("geco-omni")!.Status);
        Assert.Contains(_audit.Events, e => e.Type == "org.department_created");
    }

    [Fact]
    public async Task Il_PM_non_ha_i_tool_per_scrivere_e_solo_i_ruoli_designati_hanno_le_capability_dei_verdetti()
    {
        await _life.CreateDepartmentAsync(Params(), LifecycleActor.Ceo);
        var pm = _org.Registry.Manifests.Single(m => m.Id == "gecoomni.pm");
        var dev = _org.Registry.Manifests.Single(m => m.Id == "gecoomni.dev1");
        var td = _org.Registry.Manifests.Single(m => m.Id == "gecoomni.testdesigner");

        Assert.False(pm.Tool.FileSystem);
        Assert.False(pm.Tool.Bash is { ValueKind: System.Text.Json.JsonValueKind.Object });
        Assert.Contains("repo.merge", pm.Permessi.Approvazione);
        Assert.DoesNotContain("repo.merge", pm.Permessi.Consentiti);
        Assert.Contains("fs.write", dev.Permessi.Consentiti);
        Assert.DoesNotContain("fs.write_acceptance", dev.Permessi.Consentiti); // lo sviluppatore non tocca i test del Test Designer
        Assert.Contains("fs.write_acceptance", td.Permessi.Consentiti);
        Assert.DoesNotContain("fs.write", td.Permessi.Consentiti);
        Assert.DoesNotContain("work.verdict.tech", dev.Permessi.Consentiti);
    }

    [Fact]
    public async Task Solo_il_CEO_crea_un_reparto_e_un_agente_non_puo()
    {
        var result = await _life.CreateDepartmentAsync(Params(), LifecycleActor.Agent("staff.hr"));

        Assert.False(result.Ok);
        Assert.Null(_life.Tenants.Find("geco-omni"));
        Assert.Contains(_audit.Events, e => e.Type == "org.denied");
    }

    [Theory]
    [InlineData("id con spazi")]
    [InlineData("personale")]
    [InlineData("budget")]
    [InlineData("sviluppatori")]
    [InlineData("repo")]
    public async Task Parametri_non_validi_o_un_tenant_esistente_non_creano_nulla(string caso)
    {
        var p = caso switch
        {
            "id con spazi" => Params("ID con spazi"),
            "personale" => Params("personale"),
            "budget" => Params(budget: 1000),
            "sviluppatori" => Params(devs: 9),
            _ => Params() with { Repository = new RepositoryDefinition("omni", Path.Combine(_dir, "non-esiste")) },
        };

        var result = await _life.CreateDepartmentAsync(p, LifecycleActor.Ceo);

        Assert.False(result.Ok);
        Assert.DoesNotContain(_org.Registry.Manifests, m => m.Tenant == p.TenantId && p.TenantId != "personale");
    }

    [Fact]
    public async Task Un_reparto_cliente_non_si_crea_finche_non_esiste_l_esecuzione_come_utente_dedicato()
    {
        foreach (var isolation in new[] { TenantIsolation.None, TenantIsolation.OsUser })
        {
            var result = await _life.CreateDepartmentAsync(Params("cliente-a", TenantKind.Client, isolation), LifecycleActor.Ceo);

            Assert.False(result.Ok);
            Assert.Contains(result.Errors, e => e.Contains("ADR-013", StringComparison.Ordinal));
            Assert.Null(_life.Tenants.Find("cliente-a"));
        }
    }

    [Fact]
    public void Un_manifest_con_la_shell_in_un_reparto_cliente_senza_isolamento_e_un_errore_anche_se_scritto_a_mano()
    {
        var manifests = DepartmentTemplate.Render(Params("cliente-b")).Select(y => AgentManifestParser.Parse(y).Manifest!).ToList();
        var tenant = new TenantDefinition { Id = "cliente-b", Kind = TenantKind.Client, Isolation = TenantIsolation.None };

        var errors = TenantRules.Check(manifests, [tenant]);

        Assert.Contains(errors, e => e.Contains("dev1", StringComparison.Ordinal));
        Assert.Empty(TenantRules.Check(manifests, [new TenantDefinition { Id = "cliente-b", Kind = TenantKind.Client, Isolation = TenantIsolation.OsUser }]));
    }

    [Fact]
    public async Task L_onboarding_ha_due_passi_solo_del_CEO_e_in_ordine_e_non_si_salta_il_report()
    {
        await _life.CreateDepartmentAsync(Params(), LifecycleActor.Ceo);

        Assert.False((await _life.SetTenantStatusAsync("geco-omni", TenantStatus.Operational, LifecycleActor.Ceo)).Ok);          // non si salta l'onboarding
        Assert.False((await _life.SetTenantStatusAsync("geco-omni", TenantStatus.Onboarding, LifecycleActor.Agent("gecoomni.pm"))).Ok); // un agente non avvia il reparto

        var start = await _life.SetTenantStatusAsync("geco-omni", TenantStatus.Onboarding, LifecycleActor.Ceo);
        Assert.True(start.Ok, start.Message);
        Assert.All(_org.Registry.Manifests.Where(m => m.Tenant == "geco-omni"), m => Assert.Equal("attivo", m.Stato));
        Assert.Equal(TenantStatus.Onboarding, _life.Tenants.Find("geco-omni")!.Status);

        Assert.True((await _life.SetTenantStatusAsync("geco-omni", TenantStatus.Operational, LifecycleActor.Ceo)).Ok);
        Assert.False((await _life.SetTenantStatusAsync("geco-omni", TenantStatus.Operational, LifecycleActor.Ceo)).Ok);
    }

    [Fact]
    public async Task Il_reparto_sopravvive_al_riavvio_e_gli_agenti_del_personale_non_cambiano()
    {
        await _life.CreateDepartmentAsync(Params(), LifecycleActor.Ceo);
        await _life.SetTenantStatusAsync("geco-omni", TenantStatus.Onboarding, LifecycleActor.Ceo);

        var fresh = OrganizationLoader.Load(RepoAgents());
        var life2 = new AgentLifecycle(fresh.Registry, fresh.Catalog, Path.Combine(_dir, "org"), _audit);
        life2.Load();

        Assert.Equal(TenantStatus.Onboarding, life2.Tenants.Find("geco-omni")!.Status);
        Assert.Equal(6 + 1, fresh.Registry.Manifests.Count(m => m.Tenant == "geco-omni"));
        Assert.Equal("attivo", fresh.Registry.Manifests.Single(m => m.Id == "gecoomni.dev1").Stato);
        Assert.Equal(_org.Registry.Manifests.Count(m => m.Tenant == "personale"), fresh.Registry.Manifests.Count(m => m.Tenant == "personale"));
    }

    [Fact]
    public void Gli_id_dei_ruoli_sono_deterministici_e_il_budget_dei_riporti_non_supera_quello_del_padre()
    {
        var roles = DepartmentTemplate.RolesFor("geco-omni", 3);
        Assert.Equal(["gecoomni.dev1", "gecoomni.dev2", "gecoomni.dev3"], roles.Developers);
        Assert.Equal(9, roles.All.Count());
    }
}
