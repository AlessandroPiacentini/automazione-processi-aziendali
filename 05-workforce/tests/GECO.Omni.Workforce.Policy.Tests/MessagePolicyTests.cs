using System.Text.Json;
using Xunit;

namespace GECO.Omni.Workforce.Policy.Tests;

public sealed class MessagePolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeRegistry _registry = new FakeRegistry()
        .Add(Agents.Make("mgr.operations", reportsTo: "dir.generale", level: "manager"))
        .Add(Agents.Make("ops.calendario", reportsTo: "mgr.operations", lateral: ["sales.lead-setting"]))
        .Add(Agents.Make("ops.dev", reportsTo: "mgr.operations"))
        .Add(Agents.Make("sales.lead-setting", reportsTo: "mgr.sales", lateral: ["ops.calendario"]))
        .Add(Agents.Make("dir.generale", reportsTo: null, level: "direttore"))
        .Add(Agents.Make("cons.cliente-beta.pm", tenant: "cliente-beta", reportsTo: null))
        .Add(Agents.Make("ops.bozza", reportsTo: "mgr.operations", state: AgentState.Draft));

    private MessagePolicy Policy() => new(_registry);

    private static DecisionRecord Decision(string rationale = "Motivazione sufficientemente lunga") => new(rationale, [], []);

    private static BusMessage Msg(string from, string to, MessageType type, string tenant = "personale", DecisionRecord? decision = null,
        DateTimeOffset? expires = null, ExpiryAction? onExpire = null, string? correlation = "thr_1") =>
        new("msg_1", "trc_1", "spn_1", null, correlation, tenant, BusAddress.TryParse(from)!.Value, BusAddress.TryParse(to)!.Value, type,
            NotificationPriority.Normal, TrustLevel.Internal, JsonDocument.Parse("{}").RootElement, decision, expires, onExpire, Now);

    private void AssertOk(BusMessage m) { var v = Policy().Evaluate(m); Assert.True(v.Allowed, v.Reason); }

    private string AssertRejected(BusMessage m) { var v = Policy().Evaluate(m); Assert.False(v.Allowed); return v.Reason!; }

    [Fact]
    public void Una_delega_ai_propri_riporti_diretti_passa_e_agli_altri_no()
    {
        AssertOk(Msg("agent:mgr.operations", "agent:ops.calendario", MessageType.Delegate, decision: Decision()));
        Assert.Contains("ORG-1", AssertRejected(Msg("agent:mgr.operations", "agent:sales.lead-setting", MessageType.Delegate, decision: Decision())), StringComparison.Ordinal);
        Assert.Contains("ORG-1", AssertRejected(Msg("agent:ops.calendario", "agent:mgr.operations", MessageType.Delegate, decision: Decision())), StringComparison.Ordinal);
        Assert.Contains("ORG-1", AssertRejected(Msg("agent:ops.calendario", "agent:ops.dev", MessageType.Delegate, decision: Decision())), StringComparison.Ordinal);
    }

    [Fact]
    public void Non_si_delega_attraverso_i_tenant()
    {
        Assert.Contains("ORG-8", AssertRejected(Msg("agent:dir.generale", "agent:cons.cliente-beta.pm", MessageType.Delegate, decision: Decision())), StringComparison.Ordinal);
        Assert.Contains("ORG-8", AssertRejected(Msg("agent:cons.cliente-beta.pm", "agent:ops.calendario", MessageType.Lateral, tenant: "cliente-beta")), StringComparison.Ordinal);
    }

    [Fact]
    public void Un_messaggio_laterale_vuole_la_relazione_in_entrambi_i_manifest()
    {
        AssertOk(Msg("agent:ops.calendario", "agent:sales.lead-setting", MessageType.Lateral));
        AssertOk(Msg("agent:sales.lead-setting", "agent:ops.calendario", MessageType.Lateral));
        Assert.Contains("ORG-2", AssertRejected(Msg("agent:ops.calendario", "agent:ops.dev", MessageType.Lateral)), StringComparison.Ordinal);
        // solo da un lato non basta
        _registry.Add(Agents.Make("mkt.content", reportsTo: "mgr.marketing", lateral: ["ops.calendario"]));
        Assert.Contains("ORG-2", AssertRejected(Msg("agent:mkt.content", "agent:ops.calendario", MessageType.Lateral)), StringComparison.Ordinal);
    }

    [Fact]
    public void L_escalation_va_solo_al_responsabile_e_al_ceo_per_chi_non_ne_ha()
    {
        AssertOk(Msg("agent:ops.calendario", "agent:mgr.operations", MessageType.Escalate, decision: Decision()));
        Assert.Contains("ORG-3", AssertRejected(Msg("agent:ops.calendario", "agent:dir.generale", MessageType.Escalate, decision: Decision())), StringComparison.Ordinal);
        Assert.Contains("ORG-3", AssertRejected(Msg("agent:ops.calendario", "user", MessageType.Escalate, decision: Decision())), StringComparison.Ordinal);
        AssertOk(Msg("agent:dir.generale", "user", MessageType.Escalate, decision: Decision()));
        Assert.Contains("ORG-3", AssertRejected(Msg("agent:dir.generale", "agent:mgr.operations", MessageType.Escalate, decision: Decision())), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(MessageType.Delegate)]
    [InlineData(MessageType.Escalate)]
    [InlineData(MessageType.Complete)]
    public void Senza_decision_record_o_con_motivazione_troppo_corta_e_rifiutato(MessageType type)
    {
        var to = type == MessageType.Delegate ? "agent:ops.calendario" : type == MessageType.Escalate ? "agent:mgr.operations" : "user";
        var from = type == MessageType.Delegate ? "agent:mgr.operations" : "agent:ops.calendario";
        Assert.Contains("FR-062", AssertRejected(Msg(from, to, type)), StringComparison.Ordinal);
        Assert.Contains("FR-062", AssertRejected(Msg(from, to, type, decision: Decision("ok"))), StringComparison.Ordinal);
        Assert.Contains("FR-062", AssertRejected(Msg(from, to, type, decision: Decision("          "))), StringComparison.Ordinal);
        AssertOk(Msg(from, to, type, decision: Decision()));
    }

    [Fact]
    public void Una_confidenza_fuori_scala_e_rifiutata()
    {
        Assert.Contains("onfidenza", AssertRejected(Msg("agent:ops.calendario", "user", MessageType.Complete, decision: new DecisionRecord("Motivazione lunga abbastanza", [], [], 1.5))), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(MessageType.Ask)]
    [InlineData(MessageType.ApprovalRequest)]
    public void Ask_e_richieste_di_approvazione_vogliono_scadenza_onexpire_e_correlazione(MessageType type)
    {
        var decision = type == MessageType.ApprovalRequest ? Decision() : null;
        var future = Now.AddHours(2);
        AssertOk(Msg("agent:ops.calendario", "user", type, decision: decision, expires: future, onExpire: ExpiryAction.Skip));
        Assert.Contains("NFR-012", AssertRejected(Msg("agent:ops.calendario", "user", type, decision: decision, onExpire: ExpiryAction.Skip)), StringComparison.Ordinal);
        Assert.Contains("NFR-012", AssertRejected(Msg("agent:ops.calendario", "user", type, decision: decision, expires: future)), StringComparison.Ordinal);
        Assert.Contains("NFR-012", AssertRejected(Msg("agent:ops.calendario", "user", type, decision: decision, expires: future, onExpire: ExpiryAction.Skip, correlation: null)), StringComparison.Ordinal);
        Assert.Contains("scadenza", AssertRejected(Msg("agent:ops.calendario", "user", type, decision: decision, expires: Now.AddMinutes(-1), onExpire: ExpiryAction.Skip)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(MessageType.Task)]
    [InlineData(MessageType.Answer)]
    [InlineData(MessageType.ApprovalResult)]
    [InlineData(MessageType.Event)]
    public void Un_agente_non_puo_emettere_task_risposte_approvazioni_o_eventi_di_sistema(MessageType type) =>
        AssertRejected(Msg("agent:ops.calendario", "agent:ops.dev", type));

    [Fact]
    public void Un_agente_scrive_al_ceo_non_agli_altri_con_notify_ask_approval()
    {
        AssertOk(Msg("agent:ops.calendario", "user", MessageType.Notify));
        AssertRejected(Msg("agent:ops.calendario", "agent:ops.dev", MessageType.Notify));
        AssertRejected(Msg("agent:ops.calendario", "agent:ops.dev", MessageType.Ask, expires: Now.AddHours(1), onExpire: ExpiryAction.Skip));
    }

    [Fact]
    public void Mittenti_sconosciuti_fuori_servizio_o_di_un_altro_tenant_sono_rifiutati()
    {
        AssertRejected(Msg("agent:ops.fantasma", "user", MessageType.Notify));
        AssertRejected(Msg("agent:ops.bozza", "user", MessageType.Notify));
        AssertRejected(Msg("agent:ops.calendario", "user", MessageType.Notify, tenant: "cliente-beta"));
    }

    [Fact]
    public void Solo_ceo_router_e_sistema_emettono_task_e_il_ceo_non_emette_altro()
    {
        AssertOk(Msg("user", "agent:ops.calendario", MessageType.Task));
        AssertOk(Msg("router", "agent:ops.calendario", MessageType.Task));
        AssertOk(Msg("user", "agent:ops.calendario", MessageType.Answer));
        AssertRejected(Msg("user", "agent:ops.calendario", MessageType.Delegate, decision: Decision()));
        AssertRejected(Msg("router", "agent:ops.calendario", MessageType.Answer));
        AssertOk(Msg("system:scheduler", "agent:ops.calendario", MessageType.Task));
    }

    [Fact]
    public void Un_task_verso_un_agente_inesistente_o_di_un_altro_tenant_e_rifiutato()
    {
        AssertRejected(Msg("user", "agent:ops.fantasma", MessageType.Task));
        AssertRejected(Msg("user", "agent:cons.cliente-beta.pm", MessageType.Task));
        AssertOk(Msg("user", "agent:cons.cliente-beta.pm", MessageType.Task, tenant: "cliente-beta"));
    }

    [Fact]
    public void Tenant_o_id_malformati_sono_rifiutati()
    {
        AssertRejected(Msg("user", "agent:ops.calendario", MessageType.Task, tenant: "../x"));
        AssertRejected(Msg("user", "agent:ops.calendario", MessageType.Task) with { Id = "" });
        AssertRejected(Msg("user", "agent:ops.calendario", MessageType.Task) with { TraceId = " " });
        Assert.Null(BusAddress.TryParse("agent:"));
        Assert.Null(BusAddress.TryParse("pippo:x"));
        Assert.Null(BusAddress.TryParse(null));
    }

    [Fact]
    public void Gli_avanzamenti_vanno_al_committente_ma_non_a_un_agente_inesistente()
    {
        AssertOk(Msg("agent:ops.calendario", "agent:mgr.operations", MessageType.Progress));
        AssertOk(Msg("agent:ops.calendario", "user", MessageType.Fail));
        AssertRejected(Msg("agent:ops.calendario", "agent:ops.fantasma", MessageType.Progress));
        AssertRejected(Msg("agent:ops.calendario", "agent:cons.cliente-beta.pm", MessageType.Progress));
    }
}
