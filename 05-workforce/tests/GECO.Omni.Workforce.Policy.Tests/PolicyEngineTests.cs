using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using Xunit;

namespace GECO.Omni.Workforce.Policy.Tests;

public sealed class PolicyEngineTests
{
    private static readonly AgentIdentity Cal = new("ops.calendario", "personale");
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeRegistry _registry = new();
    private readonly FakeApprovals _approvals = new();
    private readonly FakeBudget _budget = new();
    private readonly FakeAudit _audit = new();
    private readonly InMemoryAgentSessionRegistry _sessions = new();
    private readonly Guid _session = Guid.NewGuid();

    private static CapabilityCatalog Catalog() => new(
        [
            new CapabilityDefinition("calendar.read", CapabilityRisk.Low, ExternalSource: true),
            new CapabilityDefinition("calendar.create_personal", CapabilityRisk.Medium),
            new CapabilityDefinition("calendar.move_with_guests", CapabilityRisk.High),
            new CapabilityDefinition("payment.send", CapabilityRisk.Critical),
            new CapabilityDefinition("bus.notify", CapabilityRisk.Low, Baseline: true),
        ],
        [
            new ToolMapping("mcp__cal__list_events", "calendar.read"),
            new ToolMapping("mcp__cal__create_event", "calendar.create_personal"),
            new ToolMapping("mcp__cal__move_event", "calendar.move_with_guests"),
            new ToolMapping("mcp__pay__send", "payment.send"),
            new ToolMapping("mcp__geco-bus__notify_user", "bus.notify"),
        ]);

    private PolicyEngine Engine() => new(_registry, Catalog(), _approvals, _budget, _audit, _sessions, new FixedTime(Now));

    private ToolCallRequest Call(string tool, string input = "{}", AgentIdentity? who = null) =>
        new(who ?? Cal, _session, tool, Agents.Json(input), "toolu_1");

    private void Register(TrustLevel trust = TrustLevel.Internal) =>
        _sessions.Register(new AgentSession(_session, Cal, "trc_1", "spn_1", "thr_1", trust, InMemoryAgentSessionRegistry.NewBusToken()));

    private void Calendario(AgentState state = AgentState.Active, string[]? allowed = null, string[]? approval = null, string[]? denied = null, long? budget = null) =>
        _registry.Add(Agents.Make(state: state, allowed: allowed ?? ["calendar.read", "calendar.create_personal"], approval: approval ?? ["calendar.move_with_guests"], denied: denied, budget: budget));

    [Fact]
    public async Task Un_agente_sconosciuto_e_negato()
    {
        var d = await Engine().EvaluateToolCallAsync(Call("mcp__cal__list_events"));
        Assert.Equal(ToolCallVerdict.Deny, d.Verdict);
    }

    [Theory]
    [InlineData(AgentState.Draft)]
    [InlineData(AgentState.Suspended)]
    [InlineData(AgentState.Retired)]
    public async Task Un_agente_non_in_servizio_non_lavora(AgentState state)
    {
        Calendario(state);
        Assert.Equal(ToolCallVerdict.Deny, (await Engine().EvaluateToolCallAsync(Call("mcp__cal__list_events"))).Verdict);
    }

    [Fact]
    public async Task Un_tool_fuori_catalogo_e_negato_anche_se_il_manifest_dice_tutto()
    {
        Calendario(allowed: ["*"], denied: []);
        var d = await Engine().EvaluateToolCallAsync(Call("Bash", """{"command":"rm -rf /"}"""));
        Assert.Equal(ToolCallVerdict.Deny, d.Verdict);
        Assert.Contains("catalogo", d.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Una_capability_consentita_passa_e_una_non_elencata_no()
    {
        Calendario(approval: []);
        Assert.Equal(ToolCallVerdict.Allow, (await Engine().EvaluateToolCallAsync(Call("mcp__cal__list_events"))).Verdict);
        Assert.Equal(ToolCallVerdict.Deny, (await Engine().EvaluateToolCallAsync(Call("mcp__cal__move_event"))).Verdict);
    }

    [Fact]
    public async Task Vietato_prevale_su_consentito_di_pari_specificita()
    {
        Calendario(allowed: ["calendar.read"], denied: ["calendar.read"]);
        Assert.Equal(ToolCallVerdict.Deny, (await Engine().EvaluateToolCallAsync(Call("mcp__cal__list_events"))).Verdict);
    }

    [Fact]
    public async Task Senza_approvazione_la_capability_con_approvazione_e_negata_e_il_motivo_indica_come_chiederla()
    {
        Calendario();
        var d = await Engine().EvaluateToolCallAsync(Call("mcp__cal__move_event", """{"id":"e1","to":"15:00"}"""));
        Assert.Equal(ToolCallVerdict.Deny, d.Verdict);
        Assert.Contains("request_approval", d.Reason, StringComparison.Ordinal);
    }

    private async Task<string> Approve(string tool, string input, DateTimeOffset? at = null)
    {
        var id = "thr_" + Guid.NewGuid().ToString("N");
        await _approvals.CreateAsync(new ApprovalRecord(id, Cal, "calendar.move_with_guests", tool, ToolCallHasher.Hash(Agents.Json(input)), "anteprima", "trc_1", Now, Now.AddHours(1)));
        await _approvals.DecideAsync(id, ApprovalStatus.Approved, "ceo", null, at ?? Now);
        return id;
    }

    [Fact]
    public async Task L_approvazione_vale_una_volta_sola_e_per_gli_stessi_argomenti()
    {
        Register();
        Calendario();
        const string input = """{"id":"e1","to":"15:00"}""";
        await Approve("mcp__cal__move_event", input);
        var engine = Engine();

        // argomenti diversi: negata, e l'approvazione resta intatta
        Assert.Equal(ToolCallVerdict.Deny, (await engine.EvaluateToolCallAsync(Call("mcp__cal__move_event", """{"id":"e1","to":"18:00"}"""))).Verdict);
        // stessi argomenti, chiavi in altro ordine: passa
        Assert.Equal(ToolCallVerdict.Allow, (await engine.EvaluateToolCallAsync(Call("mcp__cal__move_event", """{"to":"15:00","id":"e1"}"""))).Verdict);
        // seconda volta: consumata
        Assert.Equal(ToolCallVerdict.Deny, (await engine.EvaluateToolCallAsync(Call("mcp__cal__move_event", input))).Verdict);
        Assert.Contains(_audit.Events, e => e.Type == AuditEventTypes.ApprovalConsumed);
    }

    [Fact]
    public async Task L_approvazione_di_un_altro_agente_non_vale()
    {
        Calendario();
        const string input = """{"id":"e1"}""";
        var other = new AgentIdentity("ops.dev", "personale");
        _registry.Add(Agents.Make("ops.dev", allowed: [], approval: ["calendar.move_with_guests"]));
        var id = "thr_x";
        await _approvals.CreateAsync(new ApprovalRecord(id, other, "calendar.move_with_guests", "mcp__cal__move_event", ToolCallHasher.Hash(Agents.Json(input)), "p", "trc", Now, Now.AddHours(1)));
        await _approvals.DecideAsync(id, ApprovalStatus.Approved, "ceo", null, Now);

        Assert.Equal(ToolCallVerdict.Deny, (await Engine().EvaluateToolCallAsync(Call("mcp__cal__move_event", input))).Verdict);
    }

    [Fact]
    public async Task Un_rifiuto_o_una_approvazione_scaduta_non_sbloccano()
    {
        Calendario();
        const string input = """{"id":"e1"}""";
        await Approve("mcp__cal__move_event", input, at: Now.AddHours(-2)); // utilizzabile fino a Now-1h30
        Assert.Equal(ToolCallVerdict.Deny, (await Engine().EvaluateToolCallAsync(Call("mcp__cal__move_event", input))).Verdict);

        const string rejected = "thr_r";
        await _approvals.CreateAsync(new ApprovalRecord(rejected, Cal, "calendar.move_with_guests", "mcp__cal__move_event", ToolCallHasher.Hash(Agents.Json(input)), "p", "t", Now, Now.AddHours(1)));
        await _approvals.DecideAsync(rejected, ApprovalStatus.Rejected, "ceo", null, Now);
        Assert.Equal(ToolCallVerdict.Deny, (await Engine().EvaluateToolCallAsync(Call("mcp__cal__move_event", input))).Verdict);
    }

    [Fact]
    public async Task Una_capability_critica_chiede_approvazione_anche_se_il_manifest_la_consente()
    {
        Calendario(allowed: ["payment.send"]);
        var d = await Engine().EvaluateToolCallAsync(Call("mcp__pay__send", """{"amount":10}"""));
        Assert.Equal(ToolCallVerdict.Deny, d.Verdict);
        Assert.Contains("approvazione", d.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_azione_rischiosa_su_input_esterni_chiede_approvazione_anche_se_consentita()
    {
        Register(TrustLevel.ExternalSanitized);
        Calendario(allowed: ["calendar.move_with_guests", "calendar.read"], approval: []);
        var engine = Engine();

        Assert.Equal(ToolCallVerdict.Deny, (await engine.EvaluateToolCallAsync(Call("mcp__cal__move_event"))).Verdict);
        Assert.Equal(ToolCallVerdict.Allow, (await engine.EvaluateToolCallAsync(Call("mcp__cal__list_events"))).Verdict); // rischio basso: passa
    }

    [Fact]
    public async Task Leggere_contenuto_di_terzi_contamina_la_sessione_e_da_li_le_azioni_rischiose_chiedono_approvazione()
    {
        Register(TrustLevel.Internal);
        Calendario(allowed: ["calendar.read", "calendar.move_with_guests"], approval: []);
        var engine = Engine();

        Assert.Equal(ToolCallVerdict.Allow, (await engine.EvaluateToolCallAsync(Call("mcp__cal__move_event"))).Verdict); // prima di leggere: passa
        Assert.Equal(ToolCallVerdict.Allow, (await engine.EvaluateToolCallAsync(Call("mcp__cal__list_events"))).Verdict);
        Assert.Equal(TrustLevel.ExternalSanitized, _sessions.Resolve(_session)!.Trust);
        Assert.Equal(ToolCallVerdict.Deny, (await engine.EvaluateToolCallAsync(Call("mcp__cal__move_event"))).Verdict);     // dopo: serve il CEO
    }

    [Fact]
    public async Task Una_tool_call_senza_sessione_risolvibile_e_trattata_come_esterna()
    {
        // niente Register(): il trust non si conosce, e quando non si conosce si assume il peggio
        Calendario(allowed: ["calendar.move_with_guests"], approval: []);
        Assert.Equal(ToolCallVerdict.Deny, (await Engine().EvaluateToolCallAsync(Call("mcp__cal__move_event"))).Verdict);
    }

    [Fact]
    public async Task La_stessa_azione_su_input_interni_passa()
    {
        Register(TrustLevel.Internal);
        Calendario(allowed: ["calendar.move_with_guests"], approval: []);
        Assert.Equal(ToolCallVerdict.Allow, (await Engine().EvaluateToolCallAsync(Call("mcp__cal__move_event"))).Verdict);
    }

    [Fact]
    public async Task Le_capability_di_base_valgono_anche_con_vietati_asterisco_ma_non_se_vietate_apposta()
    {
        Calendario(allowed: [], approval: []);
        Assert.Equal(ToolCallVerdict.Allow, (await Engine().EvaluateToolCallAsync(Call("mcp__geco-bus__notify_user"))).Verdict);

        var muto = new AgentIdentity("ops.muto", "personale");
        _registry.Add(Agents.Make("ops.muto", denied: ["*", "bus.notify"]));
        Assert.Equal(ToolCallVerdict.Deny, (await Engine().EvaluateToolCallAsync(Call("mcp__geco-bus__notify_user", who: muto))).Verdict);

        var muto2 = new AgentIdentity("ops.muto2", "personale");
        _registry.Add(Agents.Make("ops.muto2", denied: ["bus.*"]));
        Assert.Equal(ToolCallVerdict.Deny, (await Engine().EvaluateToolCallAsync(Call("mcp__geco-bus__notify_user", who: muto2))).Verdict);
    }

    [Fact]
    public async Task A_budget_esaurito_si_ferma_il_lavoro_ma_non_la_notifica()
    {
        Calendario(budget: 1000);
        _budget.Used = 1000;
        var engine = Engine();

        var d = await engine.EvaluateToolCallAsync(Call("mcp__cal__list_events"));
        Assert.Equal(ToolCallVerdict.Deny, d.Verdict);
        Assert.Contains("Budget", d.Reason, StringComparison.Ordinal);
        Assert.Equal(ToolCallVerdict.Allow, (await engine.EvaluateToolCallAsync(Call("mcp__geco-bus__notify_user"))).Verdict);

        _budget.Used = 999;
        Assert.Equal(ToolCallVerdict.Allow, (await engine.EvaluateToolCallAsync(Call("mcp__cal__list_events"))).Verdict);
    }

    [Fact]
    public async Task Se_l_audit_non_scrive_anche_una_tool_call_consentita_e_negata()
    {
        Calendario();
        _audit.Fail = true;
        var d = await Engine().EvaluateToolCallAsync(Call("mcp__cal__list_events"));
        Assert.Equal(ToolCallVerdict.Deny, d.Verdict);
        Assert.Contains("Audit", d.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_errore_interno_e_una_negazione_senza_dettagli_per_l_agente()
    {
        _registry.Throw = new InvalidOperationException("connessione a /srv/db fallita");
        var d = await Engine().EvaluateToolCallAsync(Call("mcp__cal__list_events"));
        Assert.Equal(ToolCallVerdict.Deny, d.Verdict);
        Assert.DoesNotContain("/srv/db", d.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ogni_decisione_e_in_audit_con_trace_e_hash_degli_argomenti()
    {
        Register();
        Calendario();
        await Engine().EvaluateToolCallAsync(Call("mcp__cal__create_event", """{"title":"Call","password":"hunter2hunter2"}"""));
        await Engine().EvaluateToolCallAsync(Call("Bash", """{"command":"ls"}"""));

        Assert.Equal(2, _audit.Events.Count);
        var allowed = _audit.Events[0];
        Assert.Equal(AuditEventTypes.ToolAllowed, allowed.Type);
        Assert.Equal("agent:ops.calendario", allowed.Actor);
        Assert.Equal("trc_1", allowed.TraceId);
        Assert.Equal("personale", allowed.Tenant);
        var data = allowed.Data!.Value;
        Assert.Equal("calendar.create_personal", data.GetProperty("capability").GetString());
        Assert.Equal(ToolCallHasher.Hash(Agents.Json("""{"title":"Call","password":"hunter2hunter2"}""")), data.GetProperty("argumentsHash").GetString());
        Assert.Equal(AuditEventTypes.ToolBlocked, _audit.Events[1].Type);
    }

    [Fact]
    public async Task Gli_argomenti_enormi_non_finiscono_in_audit_ma_il_loro_hash_si()
    {
        Calendario();
        var big = JsonSerializer.Serialize(new { title = new string('x', 10_000) });
        await Engine().EvaluateToolCallAsync(Call("mcp__cal__create_event", big));
        var data = _audit.Events.Single().Data!.Value;
        Assert.False(data.TryGetProperty("arguments", out _));
        Assert.True(data.GetProperty("argumentsLength").GetInt32() > 10_000);
        Assert.NotEmpty(data.GetProperty("argumentsHash").GetString()!);
    }

    [Fact]
    public void L_ispezione_dice_cosa_serve_senza_consumare_nulla()
    {
        Calendario();
        var engine = Engine();
        var input = Agents.Json("{}");

        Assert.Equal(ToolRequirementKind.NoApprovalNeeded, engine.Inspect(Cal, "mcp__cal__list_events", input, TrustLevel.Internal).Kind);
        var needs = engine.Inspect(Cal, "mcp__cal__move_event", input, TrustLevel.Internal);
        Assert.Equal(ToolRequirementKind.NeedsApproval, needs.Kind);
        Assert.Equal("calendar.move_with_guests", needs.Capability);
        Assert.Equal("alto", needs.Risk);
        Assert.Equal(ToolRequirementKind.NotPermitted, engine.Inspect(Cal, "mcp__pay__send", input, TrustLevel.Internal).Kind);
        Assert.Equal(ToolRequirementKind.NotPermitted, engine.Inspect(Cal, "Bash", input, TrustLevel.Internal).Kind);
        Assert.Equal(ToolRequirementKind.NotPermitted, engine.Inspect(new AgentIdentity("ops.fantasma", "personale"), "mcp__cal__list_events", input, TrustLevel.Internal).Kind);
        Assert.Empty(_audit.Events);
    }

    [Fact]
    public void L_ispezione_segue_le_stesse_regole_della_decisione_per_taint_e_capability_critiche()
    {
        Calendario(allowed: ["calendar.move_with_guests", "payment.send"], approval: []);
        var engine = Engine();
        var input = Agents.Json("{}");

        Assert.Equal(ToolRequirementKind.NoApprovalNeeded, engine.Inspect(Cal, "mcp__cal__move_event", input, TrustLevel.Internal).Kind);
        Assert.Equal(ToolRequirementKind.NeedsApproval, engine.Inspect(Cal, "mcp__cal__move_event", input, TrustLevel.ExternalSanitized).Kind);
        Assert.Equal(ToolRequirementKind.NeedsApproval, engine.Inspect(Cal, "mcp__pay__send", input, TrustLevel.Internal).Kind);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
