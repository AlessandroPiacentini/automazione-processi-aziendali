using System.Text.Json;
using GECO.Omni.Workforce.Registry;
using Xunit;

namespace GECO.Omni.Workforce.Registry.Tests;

/// <summary>Assunzioni e cambi di stato (ORG-4, ORG-5, ORG-6, ORG-7) sull'organizzazione vera del repository.</summary>
public sealed class AgentLifecycleTests : IDisposable
{
    private sealed class Audit : IWorkforceAudit
    {
        public List<WorkforceAuditEvent> Events { get; } = [];
        public ValueTask<string> AppendAsync(WorkforceAuditEvent e, CancellationToken ct = default) { Events.Add(e); return ValueTask.FromResult("e"); }
        public ValueTask<AuditVerification> VerifyAsync(string tenant, CancellationToken ct = default) => ValueTask.FromResult(new AuditVerification(true, Events.Count, null));
        public ValueTask<IReadOnlyList<RecordedAuditEvent>> GetTraceAsync(string tenant, string traceId, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<RecordedAuditEvent>>([]);
        public ValueTask<IReadOnlyList<RecordedAuditEvent>> GetRecentAsync(string tenant, int take, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<RecordedAuditEvent>>([]);
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-life-" + Guid.NewGuid().ToString("N"));
    private readonly Audit _audit = new();
    private readonly LoadedOrganization _org;
    private AgentLifecycle _life;

    public AgentLifecycleTests()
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

    private static string Manifest(string id = "ops.report", string parent = "dir.generale", string allowed = "[calendar.read]", string approval = "[]", long budget = 100000, string state = "prova", string tenant = "personale") => $$"""
        apiVersion: workforce.geco/v1
        kind: Agent
        id: {{id}}
        tenant: {{tenant}}
        nome: "Analista dei report"
        livello: operativo
        riporta_a: {{parent}}
        ruolo_template: operativo-generico
        mansione: >
          Prepara ogni settimana un riepilogo breve dell'agenda del CEO, segnalando conflitti e buchi.
        modello: { default: haiku }
        runtime: { modo: task, max_turni_per_task: 10, timeout_task: 10m }
        trigger: [bus:task]
        requisiti: [claude-code]
        tool: { mcp: [geco-bus], browser: false, web_search: false, bash: false }
        permessi: { consentiti: {{allowed}}, approvazione: {{approval}}, vietati: ["*"] }
        budget: { token_giorno: {{budget}}, priorita: normale }
        stato: {{state}}
        """;

    // ───────────── anteprima e assunzione ─────────────

    [Fact]
    public void Una_proposta_valida_produce_la_lettera_d_assunzione_senza_scrivere_nulla()
    {
        var (letter, errors) = _life.Preview(Manifest());

        Assert.Empty(errors);
        Assert.NotNull(letter);
        var text = letter!.Render();
        Assert.Contains("ops.report", text, StringComparison.Ordinal);
        Assert.Contains("calendar.read", text, StringComparison.Ordinal);
        Assert.Contains("PROVA", text, StringComparison.Ordinal);
        Assert.Contains("token/giorno restano al responsabile (dir.generale)", text, StringComparison.Ordinal);
        Assert.Null(_org.Registry.Find("personale", "ops.report")); // un'anteprima non assume nessuno
        Assert.False(Directory.Exists(Path.Combine(_dir, "org", "agents")));
    }

    [Fact]
    public async Task Il_CEO_con_un_ok_assume_l_agente_in_prova_che_sopravvive_a_un_riavvio()
    {
        var result = await _life.HireAsync(Manifest(state: "bozza"), LifecycleActor.CeoApproved("apr_1"));

        Assert.True(result.Ok, result.Message);
        Assert.Equal(AgentState.Probation, _org.Registry.Find("personale", "ops.report")!.State); // anche se la proposta diceva «bozza»: nasce in prova
        Assert.Contains(_audit.Events, e => e.Type == "org.hired" && e.SubjectId == "ops.report");

        // riavvio: un registro nuovo dai soli manifest in git + i dati salvati
        var reloaded = OrganizationLoader.Load(RepoAgents());
        var life2 = new AgentLifecycle(reloaded.Registry, reloaded.Catalog, Path.Combine(_dir, "org"), _audit);
        life2.Load();
        Assert.Equal(AgentState.Probation, reloaded.Registry.Find("personale", "ops.report")!.State);
        Assert.Equal(["calendar.read"], reloaded.Registry.Find("personale", "ops.report")!.Allowed);
    }

    [Fact]
    public async Task Nessun_agente_e_nessun_componente_puo_assumere_e_il_tentativo_e_nell_audit()
    {
        var byAgent = await _life.HireAsync(Manifest(), LifecycleActor.Agent("staff.hr"));
        var bySystem = await _life.HireAsync(Manifest(), new LifecycleActor(LifecycleActorKind.System, "scheduler"));

        Assert.False(byAgent.Ok);
        Assert.False(bySystem.Ok);
        Assert.Contains("ORG-7", byAgent.Message, StringComparison.Ordinal);
        Assert.Null(_org.Registry.Find("personale", "ops.report"));
        Assert.Equal(2, _audit.Events.Count(e => e.Type == "org.denied"));
        Assert.Contains(_audit.Events, e => e.Type == "org.denied" && e.Actor == "agent:staff.hr");
    }

    [Theory]
    [InlineData("permessi_oltre_il_padre")]
    [InlineData("budget_oltre_il_padre")]
    [InlineData("stato_attivo")]
    [InlineData("tenant_inesistente")]
    [InlineData("id_esistente")]
    [InlineData("responsabile_inesistente")]
    [InlineData("capability_sconosciuta")]
    [InlineData("capability_critica_fra_i_consentiti")]
    [InlineData("jolly_fra_i_consentiti")]
    [InlineData("yaml_rotto")]
    public async Task Una_proposta_che_viola_le_regole_non_assume_nessuno(string caso)
    {
        var yaml = caso switch
        {
            "permessi_oltre_il_padre" => Manifest(allowed: "[fs.write, shell.build]", parent: "staff.hr"),  // HR non ha fs.write: il figlio non può averlo (ORG-4)
            "budget_oltre_il_padre" => Manifest(budget: 5_000_000),                                           // oltre ciò che resta alla direzione (ORG-5)
            "stato_attivo" => Manifest(state: "attivo"),                                                      // solo il CEO attiva (ORG-7)
            "tenant_inesistente" => Manifest(tenant: "acme"),
            "id_esistente" => Manifest(id: "ops.calendario"),
            "responsabile_inesistente" => Manifest(parent: "mgr.fantasma"),
            "capability_sconosciuta" => Manifest(allowed: "[calendar.read, magia.nera]"),
            "capability_critica_fra_i_consentiti" => Manifest(allowed: "[git.push]"),
            "jolly_fra_i_consentiti" => Manifest(allowed: "[\"*\"]"),
            _ => "questo: [non è: yaml valido",
        };

        var result = await _life.HireAsync(yaml, LifecycleActor.CeoApproved("apr_1"));

        Assert.False(result.Ok);
        Assert.NotEmpty(result.Errors);
        Assert.DoesNotContain(_audit.Events, e => e.Type == "org.hired");
        Assert.False(File.Exists(Path.Combine(_dir, "org", "agents", "personale", "ops.report.agent.yaml")));
    }

    [Fact]
    public async Task Un_manifest_enorme_e_rifiutato_prima_di_essere_letto_e_un_agente_gia_assunto_non_si_assume_due_volte()
    {
        Assert.False((await _life.HireAsync(new string('x', 40_000), LifecycleActor.Ceo)).Ok);

        Assert.True((await _life.HireAsync(Manifest(), LifecycleActor.Ceo)).Ok);
        var again = await _life.HireAsync(Manifest(), LifecycleActor.Ceo);
        Assert.False(again.Ok);
        Assert.Contains("Esiste già", again.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Il_budget_dei_riporti_non_supera_mai_quello_del_responsabile_anche_con_piu_assunzioni()
    {
        // dir.generale ha 2.000.000: mgr.operations 600k, staff.hr 150k, mgr.marketing 400k, sales 300k, quarantena 100k già allocati → restano 450.000
        Assert.True((await _life.HireAsync(Manifest("ops.uno", budget: 250_000), LifecycleActor.Ceo)).Ok);
        var second = await _life.HireAsync(Manifest("ops.due", budget: 250_000), LifecycleActor.Ceo);

        Assert.False(second.Ok);
        Assert.Contains(second.Errors, e => e.Contains("ORG-5", StringComparison.Ordinal));
    }

    // ───────────── cambi di stato ─────────────

    [Fact]
    public async Task Solo_il_CEO_attiva_sospende_e_licenzia_e_ogni_cambio_e_nell_audit()
    {
        await _life.HireAsync(Manifest(), LifecycleActor.Ceo);

        var byAgent = await _life.ChangeStateAsync("personale", "ops.report", AgentState.Active, LifecycleActor.Agent("ops.report")); // un agente non si attiva da solo (ORG-6/7)
        Assert.False(byAgent.Ok);
        Assert.Equal(AgentState.Probation, _org.Registry.Find("personale", "ops.report")!.State);

        Assert.True((await _life.ChangeStateAsync("personale", "ops.report", AgentState.Active, LifecycleActor.Ceo)).Ok);
        Assert.True((await _life.ChangeStateAsync("personale", "ops.report", AgentState.Suspended, LifecycleActor.Ceo)).Ok);
        Assert.Equal(AgentState.Suspended, _org.Registry.Find("personale", "ops.report")!.State);
        Assert.True((await _life.ChangeStateAsync("personale", "ops.report", AgentState.Active, LifecycleActor.Ceo)).Ok);
        Assert.Equal(3, _audit.Events.Count(e => e.Type == "agent.state_changed"));
    }

    [Theory]
    [InlineData(AgentState.Probation, AgentState.Suspended)]  // dalla prova non si sospende: si attiva o si licenzia
    [InlineData(AgentState.Draft, AgentState.Active)]
    public async Task Le_transizioni_non_previste_sono_rifiutate(AgentState from, AgentState to)
    {
        await _life.HireAsync(Manifest(), LifecycleActor.Ceo);
        // ops.report è in prova; per il caso «bozza → attivo» si usa dir.generale (bozza nei manifest)
        var (tenant, id) = from == AgentState.Draft ? ("personale", "dir.generale") : ("personale", "ops.report");
        var result = await _life.ChangeStateAsync(tenant, id, to, LifecycleActor.Ceo);
        Assert.False(result.Ok);
    }

    [Fact]
    public async Task Un_agente_licenziato_non_torna_e_uno_con_dei_riporti_non_si_licenzia()
    {
        await _life.HireAsync(Manifest("ops.uno"), LifecycleActor.Ceo);

        Assert.True((await _life.ChangeStateAsync("personale", "ops.uno", AgentState.Retired, LifecycleActor.Ceo)).Ok);
        var revive = await _life.ChangeStateAsync("personale", "ops.uno", AgentState.Active, LifecycleActor.Ceo);
        Assert.False(revive.Ok);

        var withReports = await _life.ChangeStateAsync("personale", "dir.generale", AgentState.Retired, LifecycleActor.Ceo);
        Assert.False(withReports.Ok);
        Assert.Contains("riporti", withReports.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gli_stati_scelti_dal_CEO_sui_manifest_in_git_sopravvivono_al_riavvio_senza_toccare_i_file_di_base()
    {
        var baseFile = Path.Combine(RepoAgents(), "personale", "ops.dev.agent.yaml");
        var before = File.ReadAllText(baseFile);

        Assert.True((await _life.ChangeStateAsync("personale", "ops.dev", AgentState.Suspended, LifecycleActor.Ceo)).Ok);

        Assert.Equal(before, File.ReadAllText(baseFile)); // il repository resta la base
        var reloaded = OrganizationLoader.Load(RepoAgents());
        var life2 = new AgentLifecycle(reloaded.Registry, reloaded.Catalog, Path.Combine(_dir, "org"), _audit);
        life2.Load();
        Assert.Equal(AgentState.Suspended, reloaded.Registry.Find("personale", "ops.dev")!.State);
        Assert.Equal(AgentState.Active, OrganizationLoader.Load(RepoAgents()).Registry.Find("personale", "ops.dev")!.State); // senza i dati salvati torna com'è in git
    }

    [Fact]
    public async Task Dati_salvati_non_piu_coerenti_con_l_organizzazione_fermano_l_avvio_con_un_messaggio()
    {
        await _life.HireAsync(Manifest(parent: "staff.hr", allowed: "[org.read]"), LifecycleActor.Ceo);
        File.WriteAllText(Path.Combine(_dir, "org", "states.json"), "{ non è json");

        var fresh = OrganizationLoader.Load(RepoAgents());
        var life2 = new AgentLifecycle(fresh.Registry, fresh.Catalog, Path.Combine(_dir, "org"), _audit);

        var ex = Assert.Throws<OrganizationException>(() => life2.Load());
        Assert.Contains(ex.Errors, e => e.Contains("states.json", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Un_registro_sostituito_e_visto_da_chi_lo_teneva_gia()
    {
        var holder = _org.Registry; // lo stesso oggetto che Runner, PolicyEngine e Bus hanno in mano
        Assert.Null(holder.Find("personale", "ops.report"));

        await _life.HireAsync(Manifest(), LifecycleActor.Ceo);

        Assert.NotNull(holder.Find("personale", "ops.report"));
        Assert.Contains(holder.Manifests, m => m.Id == "ops.report");
    }
}
