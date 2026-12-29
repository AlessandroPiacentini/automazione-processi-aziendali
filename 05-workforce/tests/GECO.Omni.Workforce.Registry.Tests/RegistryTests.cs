using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Registry;
using Xunit;

namespace GECO.Omni.Workforce.Registry.Tests;

public sealed class RegistryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-org-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    private static string RepoAgents()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Workforce.slnx")))
            dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("Radice del repository non trovata."), "workforce", "agents");
    }

    private const string Catalog = """
        capabilities:
          - { nome: bus.notify, rischio: basso, base: true }
          - { nome: calendar.read, rischio: basso }
          - { nome: calendar.create_personal, rischio: medio }
          - { nome: calendar.delete, rischio: alto }
          - { nome: payment.send, rischio: critico }
        tool:
          - { tool: "mcp__cal__list", capability: calendar.read }
        """;

    private static string Manifest(string id = "ops.calendario", string? parent = "mgr.operations", string level = "operativo", string tenant = "personale",
        string allowed = "[calendar.read]", string approval = "[calendar.delete]", string denied = "[\"*\"]", long budget = 100000, string extra = "", string state = "attivo") =>
        $$"""
        apiVersion: workforce.geco/v1
        kind: Agent
        id: {{id}}
        tenant: {{tenant}}
        nome: "Agente di prova"
        livello: {{level}}
        {{(parent is null ? "" : "riporta_a: " + parent)}}
        mansione: "Fa una cosa utile e abbastanza lunga da passare lo schema."
        modello: { default: sonnet }
        runtime: { modo: task, max_turni_per_task: 20, timeout_task: 10m }
        trigger: [bus:task]
        tool: { mcp: [geco-bus], browser: false, web_search: false, bash: false }
        permessi:
          consentiti: {{allowed}}
          approvazione: {{approval}}
          vietati: {{denied}}
        budget: { token_giorno: {{budget}} }
        stato: {{state}}
        {{extra}}
        """;

    private static AgentManifest Ok(string yaml)
    {
        var r = AgentManifestParser.Parse(yaml);
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return r.Manifest!;
    }

    private static IReadOnlyList<string> Errors(string yaml)
    {
        var r = AgentManifestParser.Parse(yaml);
        Assert.False(r.IsValid);
        return r.Errors;
    }

    // ---- manifest ----

    [Fact]
    public void Un_manifest_valido_si_legge_con_i_tipi_giusti()
    {
        var m = Ok(Manifest(extra: "input_esterni: true\nrelazioni_laterali: [mkt.content]"));
        Assert.Equal("ops.calendario", m.Id);
        Assert.Equal(100000, m.Budget.TokenGiorno);
        Assert.True(m.InputEsterni);
        Assert.Equal(AgentState.Active, m.State);
        Assert.Equal(TimeSpan.FromMinutes(10), m.TaskTimeout);
        Assert.Equal(["calendar.read"], m.Permessi.Consentiti);
        Assert.Equal(JsonValueKind.False, m.Tool.Browser!.Value.ValueKind);
    }

    [Fact]
    public void Un_numero_fra_virgolette_non_e_un_numero()
    {
        var yaml = Manifest().Replace("token_giorno: 100000", "token_giorno: \"100000\"");
        Assert.Contains(Errors(yaml), e => e.Contains("budget", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("apiVersion: workforce.geco/v1", "apiVersion: workforce.geco/v2")]
    [InlineData("id: ops.calendario", "id: Ops_Calendario")]
    [InlineData("tenant: personale", "tenant: ../altro")]
    [InlineData("livello: operativo", "livello: capo")]
    [InlineData("stato: attivo", "stato: forse")]
    public void Valori_fuori_schema_sono_rifiutati(string original, string bad)
    {
        var good = Manifest();
        Assert.Contains(original, good, StringComparison.Ordinal);
        Assert.NotEmpty(Errors(good.Replace(original, bad, StringComparison.Ordinal)));
    }

    [Fact]
    public void Un_campo_sconosciuto_e_rifiutato_non_ignorato()
    {
        Assert.NotEmpty(Errors(Manifest(extra: "super_potere: true")));
    }

    [Fact]
    public void Mancano_i_campi_obbligatori_e_il_riporto_per_chi_non_e_il_direttore()
    {
        Assert.NotEmpty(Errors(Manifest(parent: null)));
        Ok(Manifest(id: "dir.generale", parent: null, level: "direttore"));
        Assert.NotEmpty(Errors("apiVersion: workforce.geco/v1\nkind: Agent\nid: ops.x\n"));
    }

    [Fact]
    public void Yaml_malformato_ancore_chiavi_duplicate_e_piu_documenti_sono_rifiutati()
    {
        Assert.NotEmpty(Errors("a: [unclosed"));
        Assert.Contains(Errors(Manifest(extra: "x: &a 1\ny: *a")), e => e.Contains("Ancore", StringComparison.Ordinal));
        Assert.Contains(Errors(Manifest(extra: "nome: duplicata")), e => e.Contains("uplicate", StringComparison.OrdinalIgnoreCase) || e.Contains("duplicata", StringComparison.OrdinalIgnoreCase));
        Assert.NotEmpty(Errors(Manifest() + "\n---\n" + Manifest()));
        Assert.NotEmpty(Errors("- solo\n- una lista"));
    }

    [Fact]
    public void Il_modo_resident_e_rifiutato_finche_non_ci_sono_i_channels()
    {
        var yaml = Manifest().Replace("modo: task", "modo: resident");
        Assert.Contains(Errors(yaml), e => e.Contains("resident", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("10m", 10 * 60)]
    [InlineData("2h", 2 * 3600)]
    [InlineData("1d", 86400)]
    public void Le_durate_si_leggono(string text, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), AgentManifest.ParseDuration(text));

    [Theory]
    [InlineData("")]
    [InlineData("0m")]
    [InlineData("-5m")]
    [InlineData("10")]
    [InlineData("1w")]
    [InlineData("999999999999m")]
    public void Le_durate_malformate_sono_null(string text) => Assert.Null(AgentManifest.ParseDuration(text));

    // ---- catalogo ----

    [Fact]
    public void Una_capability_puo_dichiarare_che_legge_contenuto_di_terzi()
    {
        var catalog = CapabilityCatalogLoader.Load("capabilities:\n  - { nome: a.read, rischio: basso, fonte_esterna: true }\n  - { nome: a.write, rischio: alto }");
        Assert.True(catalog.Find("a.read")!.ExternalSource);
        Assert.False(catalog.Find("a.write")!.ExternalSource);
    }

    [Fact]
    public void Il_catalogo_si_legge_e_risolve_i_tool()
    {
        var catalog = CapabilityCatalogLoader.Load(Catalog);
        Assert.Equal("calendar.read", catalog.Resolve("mcp__cal__list", default)!.Name);
        Assert.True(catalog.Find("bus.notify")!.Baseline);
        Assert.Equal(CapabilityRisk.Critical, catalog.Find("payment.send")!.Risk);
    }

    [Theory]
    [InlineData("capabilities:\n  - { nome: a.b, rischio: enorme }")]
    [InlineData("capabilities:\n  - { nome: a.b, rischio: basso, colore: rosso }")]
    [InlineData("capabilities:\n  - { rischio: basso }")]
    [InlineData("capabilities:\n  - { nome: a.b, rischio: basso }\ntool:\n  - { tool: t, capability: x.y }")]
    [InlineData("capabilities:\n  - { nome: a.b, rischio: basso }\ntool:\n  - { tool: \"*\", capability: a.b }")]
    [InlineData("capabilities:\n  - { nome: a.b, rischio: basso }\ntool:\n  - { tool: t, capability: a.b, quando: [{ campo: x }] }")]
    [InlineData("capabilities: oops")]
    [InlineData("altro: 1")]
    [InlineData("- una lista")]
    public void Un_catalogo_non_valido_e_rifiutato_con_tutti_gli_errori(string yaml) =>
        Assert.Throws<FormatException>(() => CapabilityCatalogLoader.Load(yaml));

    // ---- organizzazione ----

    private static OrgValidationResult Validate(params string[] yamls) =>
        OrgValidator.Validate(yamls.Select(Ok).ToList(), CapabilityCatalogLoader.Load(Catalog));

    private static string Dir() => Manifest(id: "dir.generale", parent: null, level: "direttore", budget: 1000000, allowed: "[calendar.read, calendar.create_personal]", approval: "[calendar.delete]");

    private static string Mgr(string allowed = "[calendar.read, calendar.create_personal]", string approval = "[calendar.delete]", long budget = 500000) =>
        Manifest(id: "mgr.operations", parent: "dir.generale", level: "manager", budget: budget, allowed: allowed, approval: approval);

    [Fact]
    public void Un_albero_coerente_passa()
    {
        var result = Validate(Dir(), Mgr(), Manifest());
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
    }

    [Fact]
    public void ORG4_un_figlio_con_un_permesso_in_piu_del_padre_e_rifiutato()
    {
        var result = Validate(Dir(), Mgr(allowed: "[calendar.read]"), Manifest(allowed: "[calendar.read, calendar.create_personal]"));
        Assert.Contains(result.Errors, e => e.Contains("ORG-4", StringComparison.Ordinal));
    }

    [Fact]
    public void ORG4_consentito_dal_figlio_dove_il_padre_chiede_approvazione_e_rifiutato()
    {
        var result = Validate(Dir(), Mgr(), Manifest(allowed: "[calendar.read, calendar.delete]", approval: "[]"));
        Assert.Contains(result.Errors, e => e.Contains("ORG-4", StringComparison.Ordinal));
    }

    [Fact]
    public void ORG4_una_capability_di_base_vietata_apposta_al_padre_non_puo_restare_al_figlio()
    {
        var catalog = CapabilityCatalogLoader.Load(Catalog.Replace("  - { nome: payment.send, rischio: critico }", "  - { nome: payment.send, rischio: critico }\n  - { nome: bus.escalate, rischio: basso, base: true }", StringComparison.Ordinal));

        var parentSilenced = Manifest(id: "mgr.operations", parent: "dir.generale", level: "manager", budget: 500000, allowed: "[calendar.read, calendar.create_personal]", approval: "[calendar.delete]", denied: "[\"*\", \"bus.escalate\"]");
        var childNotSilenced = Manifest();
        var result = OrgValidator.Validate([Ok(Dir()), Ok(parentSilenced), Ok(childNotSilenced)], catalog);
        Assert.Contains(result.Errors, e => e.Contains("bus.escalate", StringComparison.Ordinal) && e.Contains("ORG-4", StringComparison.Ordinal));

        var childAlsoSilenced = Manifest(denied: "[\"*\", \"bus.escalate\"]");
        Assert.True(OrgValidator.Validate([Ok(Dir()), Ok(parentSilenced), Ok(childAlsoSilenced)], catalog).IsValid);
    }

    [Fact]
    public void ORG4_un_figlio_piu_stretto_del_padre_va_bene()
    {
        Assert.True(Validate(Dir(), Mgr(), Manifest(allowed: "[calendar.read]", approval: "[]")).IsValid);
    }

    [Fact]
    public void ORG5_la_somma_dei_budget_dei_riporti_non_supera_quello_del_padre()
    {
        var result = Validate(Dir(), Mgr(budget: 150000), Manifest(budget: 100000), Manifest(id: "ops.dev", budget: 100000));
        Assert.Contains(result.Errors, e => e.Contains("ORG-5", StringComparison.Ordinal));
        Assert.True(Validate(Dir(), Mgr(budget: 200000), Manifest(budget: 100000), Manifest(id: "ops.dev", budget: 100000)).IsValid);
    }

    [Fact]
    public void Un_responsabile_inesistente_o_di_un_altro_tenant_e_rifiutato()
    {
        Assert.Contains(Validate(Manifest()).Errors, e => e.Contains("non esiste", StringComparison.Ordinal));
        var other = Manifest(id: "mgr.operations", parent: "dir.generale", level: "manager", tenant: "cliente-beta", budget: 500000);
        Assert.Contains(Validate(Dir(), other, Manifest(tenant: "personale")).Errors, e => e.Contains("non esiste", StringComparison.Ordinal));
    }

    [Fact]
    public void Un_ciclo_di_responsabili_e_rifiutato()
    {
        var a = Manifest(id: "ops.a", parent: "ops.b");
        var b = Manifest(id: "ops.b", parent: "ops.a");
        Assert.Contains(Validate(a, b).Errors, e => e.Contains("ciclo", StringComparison.Ordinal));
        Assert.Contains(Validate(Manifest(id: "ops.s", parent: "ops.s")).Errors, e => e.Contains("sé stesso", StringComparison.Ordinal));
    }

    [Fact]
    public void Un_id_duplicato_nello_stesso_tenant_e_rifiutato_ma_in_tenant_diversi_no()
    {
        Assert.Contains(Validate(Dir(), Dir()).Errors, e => e.Contains("duplicato", StringComparison.Ordinal));
        var a = Manifest(id: "dir.generale", parent: null, level: "direttore", tenant: "personale");
        var b = Manifest(id: "dir.generale", parent: null, level: "direttore", tenant: "cliente-beta");
        Assert.True(Validate(a, b).IsValid);
    }

    [Fact]
    public void Chi_non_e_il_direttore_deve_avere_un_responsabile()
    {
        // lo schema lo impone già; il validatore lo ripete per i manifest costruiti a mano
        var m = new AgentManifest { Id = "ops.x", Tenant = "personale", Livello = "operativo", Nome = "x", Mansione = new string('m', 30), Permessi = new PermissionSpec(), Budget = new BudgetSpec { TokenGiorno = 5000 } };
        var result = OrgValidator.Validate([m], CapabilityCatalogLoader.Load(Catalog));
        Assert.Contains(result.Errors, e => e.Contains("riporta_a", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("[\"*\"]", "[]", "'*' fra i consentiti")]
    [InlineData("[calendar.reed]", "[]", "non è nel catalogo")]
    [InlineData("[payment.send]", "[]", "critica")]
    [InlineData("[pay.*]", "[]", "nessuna capability")]
    [InlineData("[Calendar.Read]", "[]", "non valida")]
    [InlineData("[calendar.read]", "[\"*\"]", "con approvazione")]
    public void Permessi_sbagliati_nel_manifest_sono_rifiutati(string allowed, string approval, string fragment)
    {
        var result = Validate(Dir(), Mgr(), Manifest(allowed: allowed, approval: approval));
        Assert.Contains(result.Errors, e => e.Contains(fragment, StringComparison.Ordinal));
    }

    [Fact]
    public void Un_prefisso_che_comprende_una_capability_critica_non_si_puo_consentire()
    {
        var result = Validate(Dir(), Mgr(), Manifest(allowed: "[payment.*]"));
        Assert.Contains(result.Errors, e => e.Contains("payment.send", StringComparison.Ordinal));
    }

    [Fact]
    public void Una_relazione_laterale_verso_un_agente_inesistente_e_un_avviso_non_un_errore()
    {
        var result = Validate(Dir(), Mgr(), Manifest(extra: "relazioni_laterali: [sales.lead-setting]"));
        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w => w.Contains("sales.lead-setting", StringComparison.Ordinal));
    }

    // ---- registro ----

    [Fact]
    public void Il_registro_espone_i_record_e_scarta_le_relazioni_laterali_inattive()
    {
        var registry = new ManifestRegistry([Ok(Dir()), Ok(Mgr()), Ok(Manifest(extra: "relazioni_laterali: [sales.lead-setting, ops.dev]")), Ok(Manifest(id: "ops.dev", allowed: "[calendar.read]"))]);

        var cal = registry.Find("personale", "ops.calendario")!;
        Assert.Equal("mgr.operations", cal.ReportsTo);
        Assert.Equal(AgentState.Active, cal.State);
        Assert.Equal(100000, cal.DailyTokenBudget);
        Assert.Equal(["ops.dev"], cal.LateralRelations);
        Assert.Equal(TimeSpan.FromMinutes(10), cal.TaskTimeout);
        Assert.Null(registry.Find("cliente-beta", "ops.calendario"));
        Assert.Null(registry.Find("personale", "ops.fantasma"));
        Assert.Equal(["dir.generale", "mgr.operations", "ops.calendario", "ops.dev"], registry.List("personale").Select(r => r.Identity.AgentId));
        Assert.Empty(registry.List("cliente-beta"));
        Assert.NotNull(registry.FindManifest("personale", "ops.dev"));
    }

    [Fact]
    public void Il_registro_rifiuta_manifest_duplicati()
    {
        Assert.Throws<ArgumentException>(() => new ManifestRegistry([Ok(Dir()), Ok(Dir())]));
    }

    // ---- cartella ----

    private void Write(string relative, string content)
    {
        var path = Path.Combine(_dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact]
    public void L_organizzazione_del_repository_si_carica_ed_e_coerente()
    {
        var org = OrganizationLoader.Load(RepoAgents());

        var cal = org.Registry.Find("personale", "ops.calendario")!;
        Assert.Equal(AgentState.Active, cal.State);
        Assert.Equal("mgr.operations", cal.ReportsTo);
        Assert.Contains("calendar.read", cal.Allowed);
        Assert.Contains("calendar.delete", cal.RequiresApproval);
        Assert.Equal(["*"], cal.Denied);

        // il catalogo del repository riconosce i tool del calendario e del bus, e niente di più
        Assert.Equal("calendar.read", org.Catalog.Resolve("mcp__geco-calendar__calendar_list_events", default)!.Name);
        Assert.Equal("calendar.delete", org.Catalog.Resolve("mcp__geco-calendar__calendar_delete_event", default)!.Name);
        Assert.Equal("calendar.create_with_guests", org.Catalog.Resolve("mcp__geco-calendar__calendar_create_event", JsonDocument.Parse("""{"attendees":["a@b.it"]}""").RootElement)!.Name);
        Assert.Equal("calendar.create_personal", org.Catalog.Resolve("mcp__geco-calendar__calendar_create_event", JsonDocument.Parse("""{"title":"x"}""").RootElement)!.Name);
        // connettore Google Calendar di claude.ai
        Assert.Equal("calendar.read", org.Catalog.Resolve("mcp__claude_ai_Google_Calendar__list_events", default)!.Name);
        Assert.Equal("calendar.move_with_guests", org.Catalog.Resolve("mcp__claude_ai_Google_Calendar__update_event", default)!.Name);
        Assert.Equal("calendar.delete", org.Catalog.Resolve("mcp__claude_ai_Google_Calendar__delete_event", default)!.Name);
        Assert.Equal("calendar.respond", org.Catalog.Resolve("mcp__claude_ai_Google_Calendar__respond_to_event", default)!.Name);
        Assert.Equal("calendar.create_personal", org.Catalog.Resolve("mcp__claude_ai_Google_Calendar__create_event", JsonDocument.Parse("""{"summary":"x","startTime":"2026-11-18T10:00:00"}""").RootElement)!.Name);
        Assert.Equal("calendar.create_with_guests", org.Catalog.Resolve("mcp__claude_ai_Google_Calendar__create_event", JsonDocument.Parse("""{"attendees":[{"email":"a@b.it"}]}""").RootElement)!.Name);
        Assert.Equal("calendar.create_with_guests", org.Catalog.Resolve("mcp__claude_ai_Google_Calendar__create_event", JsonDocument.Parse("""{"attendeeEmails":["a@b.it"]}""").RootElement)!.Name);
        // lo stesso account ha anche Gmail, Drive, Docs, CRM: nessuno è nel catalogo, quindi tutti negati
        foreach (var other in new[] { "mcp__claude_ai_Gmail__send_message", "mcp__claude_ai_Gmail__search_threads", "mcp__claude_ai_Google_Drive__read_file_content", "mcp__claude_ai_Claude_Docs__create", "mcp__claude_ai_Clienti_In_cloud__execute_operation", "mcp__plugin_playwright_playwright__browser_navigate" })
            Assert.Null(org.Catalog.Resolve(other, default));
        Assert.Null(org.Catalog.Resolve("Bash", default));
        Assert.Null(org.Catalog.Resolve("Write", default));
        Assert.Null(org.Catalog.Resolve("WebFetch", default));
        Assert.True(org.Catalog.Find("bus.notify")!.Baseline);
    }

    [Fact]
    public void Una_cartella_senza_catalogo_o_con_un_manifest_nel_tenant_sbagliato_non_carica_nulla()
    {
        Write("personale/dir.generale.agent.yaml", Dir());
        var noCatalog = Assert.Throws<OrganizationException>(() => OrganizationLoader.Load(_dir));
        Assert.Contains(noCatalog.Errors, e => e.Contains("Manca", StringComparison.Ordinal));

        Write(OrganizationLoader.CatalogFileName, Catalog);
        Write("cliente-beta/dir.generale.agent.yaml", Dir()); // tenant del file = personale, cartella = cliente-beta
        var wrongTenant = Assert.Throws<OrganizationException>(() => OrganizationLoader.Load(_dir));
        Assert.Contains(wrongTenant.Errors, e => e.Contains("non è quello della cartella", StringComparison.Ordinal));
    }

    [Fact]
    public void Il_nome_del_file_deve_essere_l_id_e_una_cartella_di_tenant_malformata_e_un_errore()
    {
        Write(OrganizationLoader.CatalogFileName, Catalog);
        Write("personale/altro-nome.agent.yaml", Dir());
        Write("Tenant Strano/x.agent.yaml", Dir());

        var ex = Assert.Throws<OrganizationException>(() => OrganizationLoader.Load(_dir));

        Assert.Contains(ex.Errors, e => e.Contains("dir.generale.agent.yaml", StringComparison.Ordinal));
        Assert.Contains(ex.Errors, e => e.Contains("Tenant Strano", StringComparison.Ordinal));
    }

    [Fact]
    public void Un_errore_di_organizzazione_in_un_solo_manifest_blocca_tutto_e_li_elenca_tutti()
    {
        Write(OrganizationLoader.CatalogFileName, Catalog);
        Write("personale/dir.generale.agent.yaml", Dir());
        Write("personale/mgr.operations.agent.yaml", Mgr(allowed: "[calendar.read]"));
        Write("personale/ops.calendario.agent.yaml", Manifest(allowed: "[calendar.read, calendar.create_personal]"));
        Write("personale/ops.rotto.agent.yaml", "id: [");

        var ex = Assert.Throws<OrganizationException>(() => OrganizationLoader.Load(_dir));

        Assert.Contains(ex.Errors, e => e.Contains("ops.rotto.agent.yaml", StringComparison.Ordinal));
        Assert.Contains(ex.Errors, e => e.Contains("ORG-4", StringComparison.Ordinal));
    }

    [Fact]
    public void Una_cartella_inesistente_e_un_errore()
    {
        Assert.Throws<OrganizationException>(() => OrganizationLoader.Load(Path.Combine(_dir, "non-esiste")));
    }
}
