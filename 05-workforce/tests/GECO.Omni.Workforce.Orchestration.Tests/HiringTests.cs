using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Registry;
using Xunit;
using static GECO.Omni.Workforce.Orchestration.Tests.Harness;

namespace GECO.Omni.Workforce.Orchestration.Tests;

/// <summary>Acceptance di Fase 3: «il CEO chiede un nuovo agente → HR propone → ✅ → in prova → /attiva» e le difese attorno (ORG-4/5/7/8).</summary>
public sealed class HiringTests : IDisposable
{
    private static readonly AgentIdentity Hr = new("staff.hr", "personale");
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private ValueTask<BusToolResult> Run(AgentSession s, string tool, string args = "{}") => _h.Tools.ExecuteAsync(s, tool, J(args));

    private static string Yaml(string id = "ops.report", string parent = "dir.generale", string allowed = "[calendar.read]", long budget = 100000) => $$"""
        apiVersion: workforce.geco/v1
        kind: Agent
        id: {{id}}
        tenant: personale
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
        permessi: { consentiti: {{allowed}}, approvazione: [], vietati: ["*"] }
        budget: { token_giorno: {{budget}}, priorita: normale }
        stato: prova
        """;

    private static string Escape(string yaml) => System.Text.Json.JsonSerializer.Serialize(yaml);

    private async Task<string> PreviewAsync(AgentSession s, string yaml)
    {
        var r = await Run(s, "preview_hire", $$"""{"manifest":{{Escape(yaml)}}}""");
        Assert.True(r.Ok, r.Text);
        return r.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]; // «Bozza <id> valida.»
    }

    [Fact]
    public async Task Il_flusso_completo_proposta_approvazione_assunzione_in_prova_e_attivazione_del_CEO()
    {
        var s = _h.StartSession(Hr);
        var info = await Run(s, "get_org_info");
        Assert.True(info.Ok, info.Text);
        Assert.Contains("dir.generale", info.Text, StringComparison.Ordinal);
        Assert.Contains("ORG-4", info.Text, StringComparison.Ordinal);

        var draft = await PreviewAsync(s, Yaml());
        Assert.Null(_h.Registry.Find("personale", "ops.report")); // la bozza non assume

        // senza approvazione l'assunzione non parte
        var early = await Run(s, "propose_hire", $$"""{"bozza":"{{draft}}"}""");
        Assert.False(early.Ok);
        Assert.Null(_h.Registry.Find("personale", "ops.report"));

        // HR chiede l'approvazione al CEO
        var ask = await Run(s, "request_approval", $$"""{"tool":"mcp__geco-bus__propose_hire","args":{"bozza":"{{draft}}"},"anteprima":"Assumere ops.report in prova","motivazione":"Richiesto dal CEO"}""");
        Assert.True(ask.Ok, ask.Text);
        var request = Assert.Single(await _h.Bus.ListOpenRequestsAsync("personale"));
        Assert.True(await _h.Approvals.DecideAsync(request.CorrelationId!, ApprovalStatus.Approved, "ceo", null, T0));

        var hired = await Run(s, "propose_hire", $$"""{"bozza":"{{draft}}"}""");
        Assert.True(hired.Ok, hired.Text);
        Assert.Equal(AgentState.Probation, _h.Registry.Find("personale", "ops.report")!.State);

        // l'approvazione è monouso: una seconda assunzione con la stessa bozza non passa (e l'agente esiste già)
        Assert.False((await Run(s, "propose_hire", $$"""{"bozza":"{{draft}}"}""")).Ok);

        // il CEO lo attiva dal suo canale
        var activated = await _h.Lifecycle.ChangeStateAsync("personale", "ops.report", AgentState.Active, LifecycleActor.Ceo);
        Assert.True(activated.Ok, activated.Message);
        Assert.Equal(AgentState.Active, _h.Registry.Find("personale", "ops.report")!.State);
    }

    [Fact]
    public async Task L_approvazione_di_una_bozza_non_vale_per_un_altra()
    {
        var s = _h.StartSession(Hr);
        var approved = await PreviewAsync(s, Yaml("ops.uno"));
        var other = await PreviewAsync(s, Yaml("ops.due"));
        await Run(s, "request_approval", $$"""{"tool":"mcp__geco-bus__propose_hire","args":{"bozza":"{{approved}}"},"anteprima":"Assumere ops.uno in prova","motivazione":"Richiesto dal CEO"}""");
        var request = Assert.Single(await _h.Bus.ListOpenRequestsAsync("personale"));
        await _h.Approvals.DecideAsync(request.CorrelationId!, ApprovalStatus.Approved, "ceo", null, T0);

        var swapped = await Run(s, "propose_hire", $$"""{"bozza":"{{other}}"}""");

        Assert.False(swapped.Ok);
        Assert.Null(_h.Registry.Find("personale", "ops.due"));
    }

    [Fact]
    public async Task Una_proposta_non_valida_e_respinta_con_i_motivi_e_non_diventa_bozza()
    {
        var s = _h.StartSession(Hr);

        var tooWide = await Run(s, "preview_hire", $$"""{"manifest":{{Escape(Yaml(allowed: "[fs.write, shell.build]", parent: "staff.hr"))}}}""");

        Assert.False(tooWide.Ok);
        Assert.Contains("ORG-4", tooWide.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ops.calendario")]
    [InlineData("mgr.operations")]
    [InlineData("ops.dev")]
    public async Task Solo_HR_puo_proporre_assunzioni_gli_altri_agenti_sono_bloccati(string agent)
    {
        var s = _h.StartSession(new AgentIdentity(agent, "personale"));

        foreach (var tool in new[] { "get_org_info", "preview_hire" })
        {
            var r = await Run(s, tool, tool == "preview_hire" ? $$"""{"manifest":{{Escape(Yaml())}}}""" : "{}");
            Assert.False(r.Ok, $"{agent} non doveva poter usare {tool}");
        }
        Assert.False((await Run(s, "propose_hire", """{"bozza":"0123456789abcdef"}""")).Ok);
    }

    [Fact]
    public async Task Una_bozza_di_un_altro_tenant_non_si_vede_e_una_scaduta_non_vale()
    {
        var drafts = _h.Drafts;
        var id = drafts.Save("cliente-x", Yaml());

        Assert.Null(drafts.Get("personale", id));          // ORG-8: ogni tenant vede le sue
        Assert.NotNull(drafts.Get("cliente-x", id));
        Assert.Null(drafts.Get("personale", "../../x"));   // un id non esadecimale non apre nessun file

        _h.Clock.Advance(HiringDrafts.Lifetime + TimeSpan.FromHours(1));
        Assert.Null(drafts.Get("cliente-x", id));
    }

    [Fact]
    public async Task Un_agente_in_prova_non_esegue_azioni_di_rischio_medio_senza_ok_e_dopo_l_attivazione_si()
    {
        var s0 = _h.StartSession(Hr);
        var draft = await PreviewAsync(s0, Yaml(allowed: "[calendar.read, calendar.create_personal]"));
        await Run(s0, "request_approval", $$"""{"tool":"mcp__geco-bus__propose_hire","args":{"bozza":"{{draft}}"},"anteprima":"Assumere ops.report in prova","motivazione":"Richiesto dal CEO"}""");
        await _h.Approvals.DecideAsync(Assert.Single(await _h.Bus.ListOpenRequestsAsync("personale")).CorrelationId!, ApprovalStatus.Approved, "ceo", null, T0);
        Assert.True((await Run(s0, "propose_hire", $$"""{"bozza":"{{draft}}"}""")).Ok);
        var worker = new AgentIdentity("ops.report", "personale");
        var session = _h.StartSession(worker);
        var create = new ToolCallRequest(worker, session.SessionId, "mcp__claude_ai_Google_Calendar__create_event", J("""{"summary":"Test","start":"2026-11-18T10:00:00Z","end":"2026-11-18T11:00:00Z"}"""), null);

        var inProbation = await _h.Policy.EvaluateToolCallAsync(create);
        Assert.NotEqual(ToolCallVerdict.Allow, inProbation.Verdict);

        await _h.Lifecycle.ChangeStateAsync("personale", "ops.report", AgentState.Active, LifecycleActor.Ceo);
        var active = await _h.Policy.EvaluateToolCallAsync(create);
        Assert.Equal(ToolCallVerdict.Allow, active.Verdict);
    }

    [Fact]
    public async Task I_comandi_del_CEO_attivano_sospendono_e_licenziano_con_conferma()
    {
        var gw = _h.NewGateway();
        await _h.Lifecycle.HireAsync(Yaml(), LifecycleActor.Ceo);

        var activate = await _h.Commands.HandleAsync("/attiva ops.report");
        Assert.Contains("✅", activate.Text, StringComparison.Ordinal);
        Assert.Equal(AgentState.Active, _h.Registry.Find("personale", "ops.report")!.State);

        Assert.Contains("✅", (await _h.Commands.HandleAsync("/sospendi ops.report")).Text, StringComparison.Ordinal);
        Assert.Equal(AgentState.Suspended, _h.Registry.Find("personale", "ops.report")!.State);

        var ask = await _h.Commands.HandleAsync("/licenzia ops.report");
        Assert.Contains("conferma", ask.Text, StringComparison.Ordinal);
        Assert.Equal(AgentState.Suspended, _h.Registry.Find("personale", "ops.report")!.State); // senza «conferma» non succede nulla

        await _h.Commands.HandleAsync("/licenzia ops.report conferma");
        Assert.Equal(AgentState.Retired, _h.Registry.Find("personale", "ops.report")!.State);
        Assert.NotNull(gw);
    }
}
