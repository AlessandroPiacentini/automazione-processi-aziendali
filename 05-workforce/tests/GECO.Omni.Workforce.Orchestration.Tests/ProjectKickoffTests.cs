using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Registry;
using Xunit;
using static GECO.Omni.Workforce.Orchestration.Tests.Harness;

namespace GECO.Omni.Workforce.Orchestration.Tests;

/// <summary>Il kickoff di un progetto: il CEO parla con HR, HR propone il reparto, il CEO approva e il codice crea il team. Nessun file di configurazione scritto a mano.</summary>
public sealed class ProjectKickoffTests : IDisposable
{
    private static readonly AgentIdentity Hr = new("staff.hr", "personale");
    private readonly Harness _h = new();
    private readonly TestRepo _repo = new();

    public void Dispose()
    {
        _repo.Dispose();
        _h.Dispose();
    }

    private ValueTask<BusToolResult> Run(AgentSession s, string tool, string args = "{}") => _h.Tools.ExecuteAsync(s, tool, J(args));

    private string Proposal(string id = "geco-omni", string? path = null) => JsonSerializer.Serialize(new
    {
        id, nome = "GECO Omni", stack = "C# .NET 10",
        repository = new { id = "omni", percorso = path ?? _repo.Path, ramo_base = "main", build = "git --version", test = "git --version" },
        regole_branch = "feature/* verso main", sviluppatori = 2, budget = 1_500_000, copertura_minima = 70,
    });

    private async Task<string> PreviewAsync(AgentSession s, string proposal)
    {
        var r = await Run(s, "preview_department", proposal);
        Assert.True(r.Ok, r.Text);
        return r.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]; // «Bozza <id> valida.»
    }

    [Fact]
    public async Task Dal_kickoff_al_reparto_creato_in_onboarding_solo_con_il_ok_del_CEO()
    {
        _repo.Write("a.txt", "x");
        _repo.Commit("base");
        var s = _h.StartSession(Hr);

        var preview = await Run(s, "preview_department", Proposal());
        Assert.True(preview.Ok, preview.Text);
        Assert.Contains(_repo.Path, preview.Text, StringComparison.Ordinal);            // il CEO vede percorso e comandi esatti
        Assert.Contains("git --version", preview.Text, StringComparison.Ordinal);
        Assert.Null(_h.Lifecycle.Tenants.Find("geco-omni"));                              // l'anteprima non crea nulla
        var draft = preview.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1];

        // senza approvazione il reparto non nasce
        Assert.False((await Run(s, "propose_department", $$"""{"bozza":"{{draft}}"}""")).Ok);
        Assert.Null(_h.Lifecycle.Tenants.Find("geco-omni"));

        var ask = await Run(s, "request_approval", $$"""{"tool":"mcp__geco-bus__propose_department","args":{"bozza":"{{draft}}"},"anteprima":"Nuovo reparto GECO Omni","motivazione":"Kickoff con il CEO"}""");
        Assert.True(ask.Ok, ask.Text);
        var request = Assert.Single(await _h.Bus.ListOpenRequestsAsync("personale"));
        Assert.True(await _h.Approvals.DecideAsync(request.CorrelationId!, ApprovalStatus.Approved, "ceo", null, T0));

        var created = await Run(s, "propose_department", $$"""{"bozza":"{{draft}}"}""");
        Assert.True(created.Ok, created.Text);
        var tenant = _h.Lifecycle.Tenants.Find("geco-omni")!;
        Assert.Equal(TenantStatus.Onboarding, tenant.Status);                             // team in servizio e onboarding avviato
        Assert.Equal(2, tenant.Developers);
        Assert.NotNull(_h.Registry.Find("geco-omni", "gecoomni.pm"));
        Assert.NotNull(_h.Registry.Find("geco-omni", "gecoomni.dev2"));
    }

    [Fact]
    public async Task Un_percorso_che_non_e_un_repository_git_o_un_reparto_cliente_non_arrivano_nemmeno_all_approvazione()
    {
        var s = _h.StartSession(Hr);
        var notGit = await Run(s, "preview_department", Proposal(path: Path.GetTempPath()));
        Assert.False(notGit.Ok);
        Assert.Contains("repository git", notGit.Text, StringComparison.Ordinal);

        _repo.Write("a.txt", "x");
        _repo.Commit("base");
        var invalidId = await Run(s, "preview_department", Proposal(id: "Geco Omni"));
        Assert.False(invalidId.Ok);
    }

    [Fact]
    public async Task L_approvazione_vale_solo_per_quella_bozza_e_una_volta()
    {
        _repo.Write("a.txt", "x");
        _repo.Commit("base");
        var s = _h.StartSession(Hr);
        var first = await PreviewAsync(s, Proposal());
        var other = await PreviewAsync(s, Proposal(id: "altro-reparto"));

        Assert.True((await Run(s, "request_approval", $$"""{"tool":"mcp__geco-bus__propose_department","args":{"bozza":"{{first}}"},"anteprima":"Nuovo reparto","motivazione":"Kickoff con il CEO"}""")).Ok);
        var request = Assert.Single(await _h.Bus.ListOpenRequestsAsync("personale"));
        Assert.True(await _h.Approvals.DecideAsync(request.CorrelationId!, ApprovalStatus.Approved, "ceo", null, T0));

        Assert.False((await Run(s, "propose_department", $$"""{"bozza":"{{other}}"}""")).Ok);   // un'altra bozza: no
        Assert.Null(_h.Lifecycle.Tenants.Find("altro-reparto"));
        Assert.True((await Run(s, "propose_department", $$"""{"bozza":"{{first}}"}""")).Ok);
        Assert.False((await Run(s, "propose_department", $$"""{"bozza":"{{first}}"}""")).Ok);   // monouso
    }

    private static string Manifest(string id, string level, string parent, string template, string allowed, long budget) => $$"""
        apiVersion: workforce.geco/v1
        kind: Agent
        id: {{id}}
        tenant: personale
        nome: "Agente {{id}}"
        livello: {{level}}
        riporta_a: {{parent}}
        ruolo_template: {{template}}
        mansione: >
          Si occupa della gestione di un progetto del CEO, con compiti chiari e limitati a quello che serve.
        modello: { default: haiku }
        runtime: { modo: task, max_turni_per_task: 10, timeout_task: 10m }
        trigger: [bus:task]
        requisiti: [claude-code]
        tool: { mcp: [geco-bus], browser: false, web_search: false, bash: false }
        permessi: { consentiti: {{allowed}}, approvazione: [], vietati: ["*"] }
        budget: { token_giorno: {{budget}}, priorita: normale }
        stato: prova
        """;

    [Fact]
    public async Task Un_progetto_non_di_sviluppo_si_apre_con_un_team_proposto_e_approvato_in_blocco()
    {
        var s = _h.StartSession(Hr);
        var manifests = new[]
        {
            Manifest("mkt.progetto-x", "manager", "dir.generale", "manager", "[calendar.read]", 200000),
            Manifest("mkt.progetto-x-editor", "operativo", "mkt.progetto-x", "operativo-generico", "[calendar.read]", 60000),
        };
        var proposal = JsonSerializer.Serialize(new { manifests });
        var preview = await Run(s, "preview_team", proposal);
        Assert.True(preview.Ok, preview.Text);
        Assert.Null(_h.Registry.Find("personale", "mkt.progetto-x"));                     // l'anteprima non assume
        var draft = preview.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1];

        Assert.False((await Run(s, "propose_team", $$"""{"bozza":"{{draft}}"}""")).Ok);   // senza ✅ no
        Assert.True((await Run(s, "request_approval", $$"""{"tool":"mcp__geco-bus__propose_team","args":{"bozza":"{{draft}}"},"anteprima":"Team del progetto X","motivazione":"Kickoff con il CEO"}""")).Ok);
        var request = Assert.Single(await _h.Bus.ListOpenRequestsAsync("personale"));
        Assert.True(await _h.Approvals.DecideAsync(request.CorrelationId!, ApprovalStatus.Approved, "ceo", null, T0));

        var hired = await Run(s, "propose_team", $$"""{"bozza":"{{draft}}"}""");
        Assert.True(hired.Ok, hired.Text);
        Assert.Equal(AgentState.Probation, _h.Registry.Find("personale", "mkt.progetto-x")!.State);
        Assert.Equal(AgentState.Probation, _h.Registry.Find("personale", "mkt.progetto-x-editor")!.State);
    }

    [Fact]
    public async Task Se_un_agente_del_team_viola_le_regole_non_ne_viene_assunto_nessuno()
    {
        var s = _h.StartSession(Hr);
        var manifests = new[]
        {
            Manifest("mkt.progetto-y", "manager", "dir.generale", "manager", "[calendar.read]", 200000),
            Manifest("mkt.progetto-y-spy", "operativo", "mkt.progetto-y", "operativo-generico", "[calendar.read, calendar.delete]", 60000), // più del suo responsabile (ORG-4)
        };
        var preview = await Run(s, "preview_team", JsonSerializer.Serialize(new { manifests }));
        Assert.False(preview.Ok);
        Assert.Contains("Agente 2", preview.Text, StringComparison.Ordinal);
        Assert.Null(_h.Registry.Find("personale", "mkt.progetto-y"));
    }
}
