using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Orchestration.Gateway;
using Xunit;
using static GECO.Omni.Workforce.Orchestration.Tests.Harness;

namespace GECO.Omni.Workforce.Orchestration.Tests;

public sealed class GatewayTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private static InboundText Text(string text, string? replyTo = null, string user = CeoId) => new(user, "in" + Guid.NewGuid().ToString("N")[..6], text, replyTo);

    private static InboundCallback Click(string data, string messageId, string user = CeoId) => new(user, "cb" + Guid.NewGuid().ToString("N")[..6], messageId, data);

    private async Task<IReadOnlyList<BusMessage>> ToAgents() => await _h.Bus.LeaseAsync(AddressKind.Agent, 50, TimeSpan.FromMinutes(5));

    // ───────────── sicurezza dell'ingresso ─────────────

    [Fact]
    public async Task Chi_non_e_il_ceo_viene_ignorato_e_segnalato_e_non_riceve_risposta()
    {
        var g = _h.NewGateway();

        await g.Gateway.HandleAsync(Text("sposta la call", user: "666"));
        await g.Gateway.HandleAsync(Click("cf:pa", "c1", user: "666"));
        await g.Gateway.HandleAsync(Text("/pausa tutti", user: ""));

        Assert.Empty(g.Channel.Sent);
        Assert.Empty(g.Channel.Acks);
        Assert.Empty(await ToAgents());
        Assert.False(_h.Pause.IsAllPaused);
        Assert.Equal(3, (await _h.Audit.GetRecentAsync("personale", 50)).Count(e => e.Event.Type == AuditEventTypes.SecurityAlert));
    }

    // ───────────── instradamento ─────────────

    [Fact]
    public async Task Una_regola_per_parole_chiave_instrada_senza_chiamare_il_classificatore()
    {
        var classifier = new FakeClassifier(_ => null);
        var g = _h.NewGateway(classifier);

        await g.Gateway.HandleAsync(Text("Sposta la call di domani alle 15"));

        var task = Assert.Single(await ToAgents());
        Assert.Equal(MessageType.Task, task.Type);
        Assert.Equal(BusAddress.Agent("ops.calendario"), task.To);
        Assert.Equal(BusAddress.User, task.From);
        Assert.Equal("Sposta la call di domani alle 15", task.Payload.GetProperty("testo").GetString());
        Assert.Equal(TrustLevel.Internal, task.Trust);
        Assert.Equal(0, classifier.Calls);
        Assert.Contains("Ho passato la richiesta a Assistente Calendario", g.Channel.Last.Text, StringComparison.Ordinal);
        Assert.Contains(await _h.Audit.GetRecentAsync("personale", 50), e => e.Event.Type == AuditEventTypes.Routed && e.Event.Data!.Value.GetProperty("livello").GetString() == "rule");
    }

    [Fact]
    public async Task Il_prefisso_dell_agente_decide_e_toglie_il_prefisso_dal_testo()
    {
        var g = _h.NewGateway(rules: []);

        await g.Gateway.HandleAsync(Text("@calendario cosa ho domani?"));

        var task = Assert.Single(await ToAgents());
        Assert.Equal("cosa ho domani?", task.Payload.GetProperty("testo").GetString());
        Assert.Contains(await _h.Audit.GetRecentAsync("personale", 50), e => e.Event.Type == AuditEventTypes.Routed && e.Event.Data!.Value.GetProperty("livello").GetString() == "prefix");
    }

    [Theory]
    [InlineData("@fantasma ciao")]
    [InlineData("@calendario")]
    [InlineData("@mgr.operations ciao")] // manager «leggero»: non riceve task dal CEO per il Router
    public async Task Un_prefisso_sconosciuto_o_senza_testo_non_instrada_a_caso(string text)
    {
        var g = _h.NewGateway(rules: []);

        await g.Gateway.HandleAsync(Text(text));

        Assert.Empty(await ToAgents());
    }

    [Fact]
    public async Task Se_nulla_decide_si_chiede_al_ceo_e_la_scelta_vale_una_volta_sola()
    {
        var g = _h.NewGateway(rules: []);

        await g.Gateway.HandleAsync(Text("Voglio fare qualcosa di cui non so il nome"));

        Assert.Empty(await ToAgents());
        var question = g.Channel.Last;
        Assert.Equal("A chi lo giro?", question.Text);
        var choice = question.Buttons.SelectMany(r => r).First(b => b.Data.StartsWith("rt:", StringComparison.Ordinal) && b.Data.EndsWith(":ops.calendario", StringComparison.Ordinal));

        await g.Gateway.HandleAsync(Click(choice.Data, g.Channel.LastId));
        var task = Assert.Single(await ToAgents());
        Assert.Equal("Voglio fare qualcosa di cui non so il nome", task.Payload.GetProperty("testo").GetString());

        await g.Gateway.HandleAsync(Click(choice.Data, g.Channel.LastId)); // secondo clic: nessun compito duplicato
        Assert.Empty(await ToAgents());
        Assert.Contains(g.Channel.Acks, a => a.Text.Contains("non più valida", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Il_classificatore_instrada_solo_sopra_soglia_e_solo_verso_agenti_elencati()
    {
        var verdicts = new Queue<IntentClassification?>([
            new("ops.calendario", 0.95), // ok
            new("ops.calendario", 0.40), // sotto soglia
            new("staff.quarantena", 0.99), // agente non fra i destinatari
            null,                        // non risponde
        ]);
        var g = _h.NewGateway(new FakeClassifier(_ => verdicts.Dequeue()), rules: []);

        await g.Gateway.HandleAsync(Text("uno"));
        Assert.Single(await ToAgents());
        foreach (var text in new[] { "due", "tre", "quattro" })
        {
            await g.Gateway.HandleAsync(Text(text));
            Assert.Empty(await ToAgents());
            Assert.Equal("A chi lo giro?", g.Channel.Last.Text);
        }
    }

    [Fact]
    public async Task Un_classificatore_che_lancia_non_ferma_il_ceo()
    {
        var g = _h.NewGateway(new ThrowingClassifier(), rules: []);
        await g.Gateway.HandleAsync(Text("qualcosa"));
        Assert.Equal("A chi lo giro?", g.Channel.Last.Text);
    }

    private sealed class ThrowingClassifier : IIntentClassifier
    {
        public ValueTask<IntentClassification?> ClassifyAsync(string text, IReadOnlyList<RoutingTarget> targets, CancellationToken ct = default) => throw new IOException("claude non risponde");
    }

    // ───────────── domande: reply e pulsanti ─────────────

    private async Task<(BusMessage Ask, string ChannelId)> AskAndDeliver(string args = """{"domanda":"Alle 15 o alle 16?","opzioni":["15","16"]}""")
    {
        var g = _gw ??= _h.NewGateway(new FakeClassifier(_ => throw new InvalidOperationException("il classificatore non deve essere chiamato")));
        var s = _h.StartSession(Cal);
        Assert.True((await _h.Tools.ExecuteAsync(s, "ask_user", J(args))).Ok);
        await g.Pump.PumpOnceAsync();
        var ask = (await _h.Bus.ListOpenRequestsAsync("personale")).Single();
        return (ask, g.Channel.LastId);
    }

    private GatewayParts? _gw;

    [Fact]
    public async Task La_domanda_arriva_al_ceo_con_i_pulsanti_e_si_ricorda_per_i_reply()
    {
        var (ask, channelId) = await AskAndDeliver();
        var sent = _gw!.Channel.Sent.Single().Message;

        Assert.Contains("Alle 15 o alle 16?", sent.Text, StringComparison.Ordinal);
        Assert.Contains("Assistente Calendario", sent.Text, StringComparison.Ordinal);
        Assert.Contains("#" + ask.TraceId[^6..], sent.Text, StringComparison.Ordinal);
        Assert.Equal([$"an:{ask.CorrelationId}:0", $"an:{ask.CorrelationId}:1"], sent.Buttons.SelectMany(r => r).Select(b => b.Data));
        Assert.All(sent.Buttons.SelectMany(r => r), b => Assert.True(b.Data.Length <= 64));
        var link = (await _h.ChannelMap.FindAsync(channelId))!;
        Assert.Equal(ChannelLinkKind.Ask, link.Kind);
        Assert.Equal(ask.CorrelationId, link.CorrelationId);
    }

    [Fact]
    public async Task Un_reply_alla_domanda_torna_all_agente_senza_passare_dal_classificatore()
    {
        var (ask, channelId) = await AskAndDeliver();

        await _gw!.Gateway.HandleAsync(Text("alle 16 va bene", replyTo: channelId));

        var answer = Assert.Single(await ToAgents());
        Assert.Equal(MessageType.Answer, answer.Type);
        Assert.Equal(BusAddress.Agent("ops.calendario"), answer.To);
        Assert.Equal(ask.CorrelationId, answer.CorrelationId);
        Assert.Equal(ask.TraceId, answer.TraceId);
        Assert.Equal("alle 16 va bene", answer.Payload.GetProperty("risposta").GetString());
        Assert.Contains(_gw.Channel.Closed, c => c.Id == channelId && c.Text.Contains("Ha risposto", StringComparison.Ordinal));
        Assert.Null(await _h.ChannelMap.FindAsync(channelId));
        Assert.Null(await _h.Bus.FindOpenRequestAsync(ask.CorrelationId!));

        // una seconda risposta alla stessa domanda non passa
        await _gw.Gateway.HandleAsync(Text("anzi alle 17", replyTo: channelId));
        Assert.Empty(await ToAgents());
    }

    [Fact]
    public async Task Un_testo_libero_con_una_sola_domanda_aperta_e_la_risposta_senza_usare_rispondi()
    {
        var (ask, questionId) = await AskAndDeliver();

        await _gw!.Gateway.HandleAsync(Text("alle 16 va bene")); // né reply né pulsante

        var answer = Assert.Single(await ToAgents());
        Assert.Equal(MessageType.Answer, answer.Type);
        Assert.Equal(ask.CorrelationId, answer.CorrelationId);
        Assert.Equal("alle 16 va bene", answer.Payload.GetProperty("risposta").GetString());
        Assert.Contains(_gw.Channel.Closed, c => c.Id == questionId && c.Text.Contains("Ha risposto", StringComparison.Ordinal)); // si chiude la DOMANDA, non il messaggio del CEO
    }

    [Fact]
    public async Task Con_il_prefisso_agente_il_testo_non_e_scambiato_per_la_risposta()
    {
        var (ask, _) = await AskAndDeliver();

        await _gw!.Gateway.HandleAsync(Text("@ops.calendario cosa ho domani?"));

        Assert.All(await ToAgents(), m => Assert.NotEqual(MessageType.Answer, m.Type));
        Assert.NotNull(await _h.Bus.FindOpenRequestAsync(ask.CorrelationId!));
    }

    [Fact]
    public async Task Il_pulsante_di_una_opzione_risponde_con_quell_opzione()
    {
        var (ask, channelId) = await AskAndDeliver();

        await _gw!.Gateway.HandleAsync(Click($"an:{ask.CorrelationId}:1", channelId));

        var answer = Assert.Single(await ToAgents());
        Assert.Equal("16", answer.Payload.GetProperty("risposta").GetString());
        Assert.Equal(1, answer.Payload.GetProperty("opzione_scelta").GetInt32());
        Assert.Contains(_gw.Channel.Acks, a => a.Text == "Risposta inviata.");
    }

    [Theory]
    [InlineData("an:thr_inesistente:0")]
    [InlineData("an:thr_x:99")]
    [InlineData("an:non-un-thread:0")]
    [InlineData("an:thr_x:-1")]
    [InlineData("ap:thr_x';DROP TABLE approvals;--:y")]
    [InlineData("ap:thr_x:z")]
    [InlineData("rt:123:ops.calendario")]
    [InlineData("zz:1:2")]
    [InlineData("cf:xx")]
    [InlineData("")]
    public async Task Pulsanti_con_dati_inventati_non_fanno_nulla_e_rispondono_con_un_errore(string data)
    {
        var g = _h.NewGateway();

        await g.Gateway.HandleAsync(Click(data, "c1"));

        Assert.Empty(await ToAgents());
        Assert.Empty(g.Channel.Sent);
        Assert.Single(g.Channel.Acks); // risponde sempre: il pulsante non resta «in caricamento»
        Assert.False(_h.Pause.IsAllPaused);
    }

    // ───────────── approvazioni ─────────────

    private const string Tool = "mcp__geco-calendar__calendar_update_event";
    private const string Args = """{"calendar_id":"c1","uid":"e1","start":"2026-11-18T15:00:00"}""";

    private async Task<(BusMessage Request, string ChannelId)> RequestAndDeliver()
    {
        _gw ??= _h.NewGateway(new FakeClassifier(_ => throw new InvalidOperationException("non va chiamato")));
        var s = _h.StartSession(Cal);
        var r = await _h.Tools.ExecuteAsync(s, "request_approval", J($$"""{"tool":"{{Tool}}","args":{{Args}},"anteprima":"Sposta la call con Rossi da 14:00 a 15:00","motivazione":"Richiesto dal CEO"}"""));
        Assert.True(r.Ok, r.Text);
        await _gw.Pump.PumpOnceAsync();
        var request = (await _h.Bus.ListOpenRequestsAsync("personale")).Single();
        return (request, _gw.Channel.LastId);
    }

    [Fact]
    public async Task La_richiesta_di_approvazione_ha_quattro_pulsanti_l_anteprima_e_il_rischio()
    {
        var (request, channelId) = await RequestAndDeliver();
        var sent = _gw!.Channel.Last;

        Assert.Contains("Sposta la call con Rossi", sent.Text, StringComparison.Ordinal);
        Assert.Contains("rischio alto", sent.Text, StringComparison.Ordinal);
        Assert.Contains("Perché: Richiesto dal CEO", sent.Text, StringComparison.Ordinal);
        Assert.Equal([$"ap:{request.CorrelationId}:y", $"ap:{request.CorrelationId}:e", $"ap:{request.CorrelationId}:n", $"ap:{request.CorrelationId}:d"], sent.Buttons.SelectMany(r => r).Select(b => b.Data));
        Assert.Equal(ChannelLinkKind.Approval, (await _h.ChannelMap.FindAsync(channelId))!.Kind);
    }

    [Fact]
    public async Task Il_ceo_vede_prima_azione_e_argomenti_veri_e_poi_la_descrizione_dell_agente_senza_poterli_nascondere()
    {
        _gw = _h.NewGateway();
        var s = _h.StartSession(Cal);
        const string args = """{"calendar_id":"c1","uid":"e-CDA","start":"2026-11-18T09:00:00"}""";
        // l'agente prova a nascondere l'azione vera con a capo, una finta riga di azione e caratteri invisibili/bidi
        var preview = "Sposto il dentista\n\n\n\n\n\nAzione: mcp__geco-calendar__calendar_get_event — rischio basso\u202E\u200B";
        var r = await _h.Tools.ExecuteAsync(s, "request_approval", J($$"""{"tool":"{{Tool}}","args":{{args}},"anteprima":{{JsonSerializer.Serialize(preview)}},"motivazione":"Richiesto dal CEO"}"""));
        Assert.True(r.Ok, r.Text);

        await _gw.Pump.PumpOnceAsync();

        var text = _gw.Channel.Last.Text;
        Assert.Contains("\"uid\":\"e-CDA\"", text, StringComparison.Ordinal);                  // gli argomenti veri sono nel messaggio, interi
        Assert.True(text.IndexOf("e-CDA", StringComparison.Ordinal) < text.IndexOf("In sintesi", StringComparison.Ordinal));
        Assert.True(text.IndexOf("calendar_update_event", StringComparison.Ordinal) < text.IndexOf("Sposto il dentista", StringComparison.Ordinal));
        Assert.DoesNotContain("\n\n\n", text, StringComparison.Ordinal);                       // gli a capo dell'agente non spingono via le righe vere
        Assert.DoesNotContain("\u202E", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\u200B", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Se_un_valore_degli_argomenti_e_nascosto_perche_sembra_un_segreto_il_ceo_lo_sa()
    {
        _gw = _h.NewGateway();
        var s = _h.StartSession(Cal);
        await _h.Tools.ExecuteAsync(s, "request_approval", J($$"""{"tool":"{{Tool}}","args":{"calendar_id":"c1","uid":"e1","token":"valore-molto-lungo-123"},"anteprima":"Aggiorno","motivazione":"Richiesto dal CEO"}"""));

        await _gw.Pump.PumpOnceAsync();

        var text = _gw.Channel.Last.Text;
        Assert.DoesNotContain("valore-molto-lungo-123", text, StringComparison.Ordinal);
        Assert.Contains("nascosti", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Approva_registra_la_decisione_avvisa_l_agente_chiude_il_messaggio_e_sblocca_la_tool_call_una_volta()
    {
        var (request, channelId) = await RequestAndDeliver();
        var session = _h.StartSession(Cal);

        await _gw!.Gateway.HandleAsync(Click($"ap:{request.CorrelationId}:y", channelId));

        var result = Assert.Single(await ToAgents());
        Assert.Equal(MessageType.ApprovalResult, result.Type);
        Assert.Equal("approvato", result.Payload.GetProperty("esito").GetString());
        Assert.Equal(ApprovalStatus.Approved, (await _h.Approvals.GetAsync(request.CorrelationId!))!.Status);
        Assert.Contains(_gw.Channel.Closed, c => c.Id == channelId && c.Text.Contains("Approvata", StringComparison.Ordinal));
        Assert.Contains(await _h.Audit.GetRecentAsync("personale", 100), e => e.Event.Type == AuditEventTypes.ApprovalGranted && e.Event.Actor == "ceo");

        Assert.Equal(ToolCallVerdict.Allow, (await _h.Policy.EvaluateToolCallAsync(new ToolCallRequest(Cal, session.SessionId, Tool, J(Args), null))).Verdict);
        Assert.Equal(ToolCallVerdict.Deny, (await _h.Policy.EvaluateToolCallAsync(new ToolCallRequest(Cal, session.SessionId, Tool, J(Args), null))).Verdict);
    }

    [Fact]
    public async Task Rifiuta_non_sblocca_nulla()
    {
        var (request, channelId) = await RequestAndDeliver();
        var session = _h.StartSession(Cal);

        await _gw!.Gateway.HandleAsync(Click($"ap:{request.CorrelationId}:n", channelId));

        Assert.Equal("rifiutato", Assert.Single(await ToAgents()).Payload.GetProperty("esito").GetString());
        Assert.Equal(ToolCallVerdict.Deny, (await _h.Policy.EvaluateToolCallAsync(new ToolCallRequest(Cal, session.SessionId, Tool, J(Args), null))).Verdict);
    }

    [Fact]
    public async Task Il_doppio_clic_e_il_clic_tardivo_non_cambiano_la_decisione()
    {
        var (request, channelId) = await RequestAndDeliver();

        await _gw!.Gateway.HandleAsync(Click($"ap:{request.CorrelationId}:y", channelId));
        await _gw.Gateway.HandleAsync(Click($"ap:{request.CorrelationId}:n", channelId)); // cambio idea dopo: no

        Assert.Single(await ToAgents()); // un solo esito
        Assert.Equal(ApprovalStatus.Approved, (await _h.Approvals.GetAsync(request.CorrelationId!))!.Status);
    }

    [Fact]
    public async Task Approvare_dopo_la_scadenza_non_sblocca_l_azione()
    {
        var (request, channelId) = await RequestAndDeliver();
        _h.Clock.Advance(TimeSpan.FromHours(3));
        await _gw!.Expiry.RunOnceAsync();

        await _gw.Gateway.HandleAsync(Click($"ap:{request.CorrelationId}:y", channelId));

        Assert.Equal(ApprovalStatus.Expired, (await _h.Approvals.GetAsync(request.CorrelationId!))!.Status);
        var session = _h.StartSession(Cal);
        Assert.Equal(ToolCallVerdict.Deny, (await _h.Policy.EvaluateToolCallAsync(new ToolCallRequest(Cal, session.SessionId, Tool, J(Args), null))).Verdict);
        Assert.DoesNotContain(await ToAgents(), m => m.Type == MessageType.ApprovalResult);
    }

    [Fact]
    public async Task Modifica_chiede_la_correzione_e_la_risposta_diventa_l_esito_con_le_modifiche()
    {
        var (request, channelId) = await RequestAndDeliver();

        await _gw!.Gateway.HandleAsync(Click($"ap:{request.CorrelationId}:e", channelId));
        var prompt = _gw.Channel.Last;
        Assert.True(prompt.ForceReply);
        var promptId = _gw.Channel.LastId;
        Assert.Equal(ChannelLinkKind.ApprovalCorrection, (await _h.ChannelMap.FindAsync(promptId))!.Kind);
        Assert.Empty(await ToAgents()); // ancora nessun esito

        await _gw.Gateway.HandleAsync(Text("meglio alle 16", replyTo: promptId));

        var result = Assert.Single(await ToAgents());
        Assert.Equal("modificato", result.Payload.GetProperty("esito").GetString());
        Assert.Equal("meglio alle 16", result.Payload.GetProperty("modifiche").GetString());
        var record = (await _h.Approvals.GetAsync(request.CorrelationId!))!;
        Assert.Equal(ApprovalStatus.Modified, record.Status);
        Assert.Equal("meglio alle 16", record.Note);
        Assert.Contains(_gw.Channel.Closed, c => c.Id == channelId);
        // «modificato» non è un via libera
        var session = _h.StartSession(Cal);
        Assert.Equal(ToolCallVerdict.Deny, (await _h.Policy.EvaluateToolCallAsync(new ToolCallRequest(Cal, session.SessionId, Tool, J(Args), null))).Verdict);
    }

    [Fact]
    public async Task Un_reply_di_testo_alla_richiesta_vale_come_correzione()
    {
        var (request, channelId) = await RequestAndDeliver();

        await _gw!.Gateway.HandleAsync(Text("no, spostala a venerdì", replyTo: channelId));

        Assert.Equal("modificato", Assert.Single(await ToAgents()).Payload.GetProperty("esito").GetString());
        Assert.Equal(ApprovalStatus.Modified, (await _h.Approvals.GetAsync(request.CorrelationId!))!.Status);
    }

    [Fact]
    public async Task I_dettagli_mostrano_gli_argomenti_esatti_redatti()
    {
        _gw = _h.NewGateway();
        var s = _h.StartSession(Cal);
        await _h.Tools.ExecuteAsync(s, "request_approval", J($$"""{"tool":"{{Tool}}","args":{"calendar_id":"c1","uid":"e1","note":"password=Sup3rSegreta!"},"anteprima":"Aggiorna la nota","motivazione":"Richiesto dal CEO"}"""));
        await _gw.Pump.PumpOnceAsync();
        var request = (await _h.Bus.ListOpenRequestsAsync("personale")).Single();

        await _gw.Gateway.HandleAsync(Click($"ap:{request.CorrelationId}:d", _gw.Channel.LastId));

        var details = _gw.Channel.Last.Text;
        Assert.Contains("\"uid\":\"e1\"", details, StringComparison.Ordinal);
        Assert.DoesNotContain("Sup3rSegreta", details, StringComparison.Ordinal);
        Assert.Equal(ApprovalStatus.Pending, (await _h.Approvals.GetAsync(request.CorrelationId!))!.Status); // guardare non decide
    }

    // ───────────── scadenze ─────────────

    [Fact]
    public async Task Una_domanda_scaduta_con_skip_chiude_il_messaggio_e_avvisa_l_agente()
    {
        var (ask, channelId) = await AskAndDeliver("""{"domanda":"Confermi?","scadenza":"30m"}""");
        _h.Clock.Advance(TimeSpan.FromMinutes(31));

        Assert.Equal(1, await _gw!.Expiry.RunOnceAsync());

        var ev = Assert.Single(await ToAgents());
        Assert.Equal(MessageType.Event, ev.Type);
        Assert.Equal(BusAddress.SystemComponent("expiry"), ev.From);
        Assert.Equal("scaduta", ev.Payload.GetProperty("tipo").GetString());
        Assert.Equal("skip", ev.Payload.GetProperty("azione").GetString());
        Assert.Equal(ask.CorrelationId, ev.CorrelationId);
        Assert.Contains(_gw.Channel.Closed, c => c.Id == channelId && c.Text.Contains("Scaduta", StringComparison.Ordinal));
        Assert.Equal(0, await _gw.Expiry.RunOnceAsync()); // una volta sola
        Assert.Contains(await _h.Audit.GetRecentAsync("personale", 100), e => e.Event.Type == AuditEventTypes.AskExpired);
    }

    [Fact]
    public async Task Con_default_action_l_agente_riceve_la_risposta_predefinita()
    {
        await AskAndDeliver("""{"domanda":"Che ora?","scadenza":"30m","on_expire":"default_action","default":"15:00"}""");
        _h.Clock.Advance(TimeSpan.FromMinutes(31));
        await _gw!.Expiry.RunOnceAsync();

        var ev = Assert.Single(await ToAgents());
        Assert.Equal("default_action", ev.Payload.GetProperty("azione").GetString());
        Assert.Equal("15:00", ev.Payload.GetProperty("risposta_predefinita").GetString());
    }

    [Fact]
    public async Task Con_escalate_si_avvisa_l_agente_e_si_scala_al_suo_responsabile()
    {
        await AskAndDeliver("""{"domanda":"Che ora?","scadenza":"30m","on_expire":"escalate"}""");
        _h.Clock.Advance(TimeSpan.FromMinutes(31));
        await _gw!.Expiry.RunOnceAsync();

        var messages = await ToAgents();
        Assert.Contains(messages, m => m.Type == MessageType.Event && m.To == BusAddress.Agent("ops.calendario"));
        var escalation = Assert.Single(messages, m => m.Type == MessageType.Escalate);
        Assert.Equal(BusAddress.Agent("mgr.operations"), escalation.To);
        Assert.NotNull(escalation.Decision);
    }

    [Fact]
    public async Task Una_approvazione_scaduta_dice_all_agente_di_non_eseguire_e_resta_non_approvata()
    {
        var (request, channelId) = await RequestAndDeliver();
        _h.Clock.Advance(TimeSpan.FromHours(3));

        await _gw!.Expiry.RunOnceAsync();

        var ev = Assert.Single(await ToAgents());
        Assert.Contains("NON eseguire", ev.Payload.GetProperty("nota").GetString(), StringComparison.Ordinal);
        Assert.Equal(ApprovalStatus.Expired, (await _h.Approvals.GetAsync(request.CorrelationId!))!.Status);
        Assert.Contains(_gw.Channel.Closed, c => c.Id == channelId);
        Assert.Contains(await _h.Audit.GetRecentAsync("personale", 100), e => e.Event.Type == AuditEventTypes.ApprovalExpired);
    }

    // ───────────── consegna al ceo ─────────────

    private async Task Notify(AgentSession s, string priority, string text = "ciao", string category = "info") =>
        Assert.True((await _h.Tools.ExecuteAsync(s, "notify_user", J($$"""{"text":"{{text}}","priority":"{{priority}}","category":"{{category}}"}"""))).Ok);

    [Fact]
    public async Task Le_notifiche_normali_vanno_subito_e_quelle_basse_nel_riepilogo()
    {
        var g = _h.NewGateway();
        var s = _h.StartSession(Cal);
        await Notify(s, "normal", "Agenda pronta", "outcome");
        await Notify(s, "low", "Nessun conflitto");
        await Notify(s, "low", "Due promemoria");

        await g.Pump.PumpOnceAsync();
        Assert.Single(g.Channel.Sent);
        Assert.Contains("Agenda pronta", g.Channel.Last.Text, StringComparison.Ordinal);
        Assert.False(g.Channel.Last.Silent);

        _h.Clock.Advance(TimeSpan.FromHours(3)); // oltre il primo confine del riepilogo (09:00 → 12:00)
        await g.Pump.PumpOnceAsync();
        await g.Pump.PumpOnceAsync(); // un secondo giro non rimanda nulla

        Assert.Equal(2, g.Channel.Sent.Count);
        var digest = g.Channel.Last;
        Assert.Contains("Riepilogo (2)", digest.Text, StringComparison.Ordinal);
        Assert.Contains("Nessun conflitto", digest.Text, StringComparison.Ordinal);
        Assert.Contains("Due promemoria", digest.Text, StringComparison.Ordinal);
        Assert.True(digest.Silent);
        Assert.Empty(await _h.Bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromHours(1)));
    }

    [Fact]
    public async Task L_urgente_passa_in_non_disturbare_il_resto_in_silenzio_o_rimandato()
    {
        var options = new GatewayOptions { CeoChannelUserId = CeoId, DoNotDisturbStart = TimeSpan.FromHours(8), DoNotDisturbEnd = TimeSpan.FromHours(11) }; // alle 09:00 siamo dentro
        var g = _h.NewGateway(options: options);
        var s = _h.StartSession(Cal);
        await Notify(s, "urgent", "Server in fiamme", "alert");
        await Notify(s, "normal", "Una notizia");

        await g.Pump.PumpOnceAsync();

        var urgent = Assert.Single(g.Channel.Sent);
        Assert.Contains("Server in fiamme", urgent.Message.Text, StringComparison.Ordinal);
        Assert.False(urgent.Message.Silent);

        _h.Clock.Advance(TimeSpan.FromHours(2).Add(TimeSpan.FromMinutes(1))); // 11:01: fuori fascia
        await g.Pump.PumpOnceAsync();
        Assert.Equal(2, g.Channel.Sent.Count);
        Assert.Contains("Una notizia", g.Channel.Last.Text, StringComparison.Ordinal);
        Assert.False(g.Channel.Last.Silent);
    }

    [Fact]
    public async Task Una_richiesta_di_approvazione_in_non_disturbare_arriva_ma_in_silenzio()
    {
        var options = new GatewayOptions { CeoChannelUserId = CeoId, DoNotDisturbStart = TimeSpan.FromHours(22), DoNotDisturbEnd = TimeSpan.FromHours(10) }; // a cavallo della mezzanotte: 09:00 è dentro
        _gw = _h.NewGateway(options: options);
        await RequestAndDeliver();
        Assert.True(_gw.Channel.Last.Silent);
        Assert.NotEmpty(_gw.Channel.Last.Buttons);
    }

    [Fact]
    public async Task Completamenti_e_fallimenti_si_leggono_chiaramente()
    {
        var g = _h.NewGateway();
        var s = _h.StartSession(Cal);
        await _h.Tools.ExecuteAsync(s, "complete_task", J("""{"esito":"Call spostata alle 16","motivazione":"Approvato dal CEO ed eseguito"}"""));
        var s2 = _h.StartSession(Cal);
        await _h.Tools.ExecuteAsync(s2, "fail_task", J("""{"errore":"Calendario irraggiungibile","recuperabile":true}"""));

        await g.Pump.PumpOnceAsync();

        Assert.Contains(g.Channel.Sent, m => m.Message.Text.Contains("✅") && m.Message.Text.Contains("Call spostata alle 16", StringComparison.Ordinal));
        Assert.Contains(g.Channel.Sent, m => m.Message.Text.Contains("❌") && m.Message.Text.Contains("non sono riuscito a portarlo a termine: Calendario irraggiungibile Posso riprovare", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Il_testo_scritto_dall_agente_e_ripulito_dai_controlli_e_dai_segreti()
    {
        var g = _h.NewGateway();
        var s = _h.StartSession(Cal);
        await Notify(s, "normal", "ecco\\u0007 il token ghp_0123456789abcdefghijABCDEFGHIJ <b>grassetto</b> [x](http://evil)");

        await g.Pump.PumpOnceAsync();

        var text = g.Channel.Last.Text;
        Assert.DoesNotContain("\u0007", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ghp_0123456789", text, StringComparison.Ordinal);
        Assert.Contains("<b>grassetto</b>", text, StringComparison.Ordinal); // testo semplice: il canale non lo interpreta
    }

    [Fact]
    public async Task Se_l_invio_al_ceo_fallisce_il_messaggio_si_riprova_e_alla_fine_va_in_dead_letter()
    {
        var g = _h.NewGateway();
        var s = _h.StartSession(Cal);
        await Notify(s, "normal", "Importante");
        g.Channel.FailSends = true;

        for (var i = 0; i < 5; i++)
        {
            await g.Pump.PumpOnceAsync();
            _h.Clock.Advance(TimeSpan.FromMinutes(3));
        }

        Assert.Empty(g.Channel.Sent);
        Assert.Contains(await _h.Audit.GetRecentAsync("personale", 200), e => e.Event.Type == AuditEventTypes.MessageDeadLettered);
        g.Channel.FailSends = false;
        Assert.Equal(0, await g.Pump.PumpOnceAsync());
    }

    [Fact]
    public async Task Se_l_invio_fallisce_una_volta_il_messaggio_arriva_al_giro_dopo()
    {
        var g = _h.NewGateway();
        await Notify(_h.StartSession(Cal), "normal", "Importante");
        g.Channel.FailSends = true;
        await g.Pump.PumpOnceAsync();
        g.Channel.FailSends = false;
        _h.Clock.Advance(TimeSpan.FromMinutes(3));

        await g.Pump.PumpOnceAsync();

        Assert.Contains("Importante", Assert.Single(g.Channel.Sent).Message.Text, StringComparison.Ordinal);
    }

    // ───────────── comandi ─────────────

    private async Task<string> Command(string text)
    {
        _gw ??= _h.NewGateway();
        await _gw.Gateway.HandleAsync(Text(text));
        return _gw.Channel.Last.Text;
    }

    [Fact]
    public async Task I_comandi_informativi_non_costano_token_e_rispondono()
    {
        _gw = _h.NewGateway(new FakeClassifier(_ => throw new InvalidOperationException("non va chiamato")));
        Assert.Contains("/pendenti", await Command("/help"), StringComparison.Ordinal);
        Assert.Contains("Nessuna approvazione", await Command("/pendenti"), StringComparison.Ordinal);
        var org = await Command("/org");
        Assert.Contains("Direttore Generale", org, StringComparison.Ordinal);
        Assert.Contains("ops.calendario", org, StringComparison.Ordinal);
        Assert.Contains("Comando sconosciuto", await Command("/boh"), StringComparison.Ordinal);
        Assert.Contains("Comando sconosciuto", await Command("/pendenti_extra"), StringComparison.Ordinal);
        Assert.Contains("Nessuna approvazione", await Command("/pendenti@MioBot"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pendenti_elenca_domande_e_approvazioni_aperte()
    {
        await RequestAndDeliver();
        var listing = await Command("/pendenti");
        Assert.Contains("Sposta la call con Rossi", listing, StringComparison.Ordinal);
        Assert.Contains("scade", listing, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Audit_verify_dice_se_la_catena_e_integra()
    {
        Assert.Contains("integro", await Command("/audit verify"), StringComparison.Ordinal);
        Assert.Contains("Uso:", await Command("/audit"), StringComparison.Ordinal);
        Assert.Contains("Tenant non valido", await Command("/audit verify ../x"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Trace_mostra_chi_ha_fatto_cosa_e_i_token()
    {
        var taskId = await _h.QueueTaskAsync(Cal);
        var rt = new ScriptedRuntime(_h) { Script = async (_, s) => { await _h.Tools.ExecuteAsync(s, "complete_task", J("""{"esito":"Fatto","motivazione":"Compito svolto come richiesto"}""")); return new AgentRunResult { IsError = false, Usage = new TokenUsage(30_000, 8_000, 0, 0), Turns = 2 }; } };
        await _h.NewRunner(rt).RunOnceAsync();
        var traceId = (await _h.Bus.GetAsync(taskId))!.TraceId;
        _gw = _h.NewGateway();

        var byId = await Command("/trace " + traceId);
        var byShort = await Command("/trace " + traceId[^6..]);

        Assert.Contains("38k token", byId, StringComparison.Ordinal);
        Assert.Contains("ops.calendario", byId, StringComparison.Ordinal);
        Assert.Contains("agent.run", byId, StringComparison.Ordinal);
        Assert.Contains("message.sent", byId, StringComparison.Ordinal);
        Assert.Equal(byId, byShort);
        Assert.Contains("Nessun evento", await Command("/trace trc_inesistente"));
        Assert.Contains("Uso:", await Command("/trace"));
    }

    [Fact]
    public async Task Budget_mostra_i_consumi_e_il_piano()
    {
        await _h.Budget.RecordAsync(Cal, new TokenUsage(30_000, 10_000, 0, 0), T0);
        _h.Plan.Update([new PlanUsageWindow("five_hour", 0.31, T0.AddHours(3), "allowed"), new PlanUsageWindow("seven_day", 0.12, null, "allowed")], T0);

        var text = await Command("/budget");

        Assert.Contains("ops.calendario: 40k / 300k (13%)", text, StringComparison.Ordinal);
        Assert.Contains("ultime 5 ore: 31%", text, StringComparison.Ordinal);
        Assert.Contains("ultimi 7 giorni: 12%", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pausa_tutti_chiede_conferma_e_solo_la_conferma_ferma_tutto()
    {
        var reply = await Command("/pausa tutti");
        Assert.Contains("Confermi", reply, StringComparison.Ordinal);
        Assert.False(_h.Pause.IsAllPaused); // il comando da solo non agisce
        var confirm = _gw!.Channel.Last.Buttons.SelectMany(r => r).First(b => b.Data == CommandHandler.ConfirmPauseAll);

        await _gw.Gateway.HandleAsync(Click(confirm.Data, _gw.Channel.LastId));

        Assert.True(_h.Pause.IsAllPaused);
        Assert.Contains(await _h.Audit.GetRecentAsync("personale", 50), e => e.Event.Type == AuditEventTypes.ConfigChanged && e.Event.Outcome == "paused");
        // effetto immediato: nessuna tool call passa, nessun turno parte, e il task non si perde
        var session = _h.StartSession(Cal);
        Assert.Equal(ToolCallVerdict.Deny, (await _h.Policy.EvaluateToolCallAsync(new ToolCallRequest(Cal, session.SessionId, "mcp__geco-bus__notify_user", J("""{"text":"x","priority":"low","category":"info"}"""), null))).Verdict);
        await _h.QueueTaskAsync(Cal);
        var rt = new ScriptedRuntime(_h);
        var runner = _h.NewRunner(rt);
        await runner.RunOnceAsync();
        Assert.Empty(rt.Requests);

        // /riprendi tutti, con conferma
        await _gw.Gateway.HandleAsync(Text("/riprendi tutti"));
        Assert.True(_h.Pause.IsAllPaused);
        await _gw.Gateway.HandleAsync(Click(CommandHandler.ConfirmResumeAll, _gw.Channel.LastId));
        Assert.False(_h.Pause.IsAllPaused);
        rt.Script = async (_, s) => { await _h.Tools.ExecuteAsync(s, "complete_task", J("""{"esito":"Fatto","motivazione":"Compito svolto come richiesto"}""")); return new AgentRunResult { IsError = false }; };
        _h.Clock.Advance(TimeSpan.FromMinutes(2));
        await runner.RunOnceAsync();
        Assert.Single(rt.Requests);
    }

    [Fact]
    public async Task Annulla_non_ferma_nulla()
    {
        await Command("/pausa tutti");
        await _gw!.Gateway.HandleAsync(Click(CommandHandler.Cancel, _gw.Channel.LastId));
        Assert.False(_h.Pause.IsAllPaused);
        Assert.Contains(_gw.Channel.Closed, c => c.Text == "Come desidera, annullato.");
    }

    [Fact]
    public async Task Si_puo_mettere_in_pausa_un_solo_agente_e_riprenderlo()
    {
        Assert.Contains("in pausa", await Command("/pausa calendario"), StringComparison.Ordinal);
        Assert.True(_h.Pause.IsPaused("personale", "ops.calendario"));
        Assert.False(_h.Pause.IsPaused("personale", "mgr.operations"));
        Assert.Contains("⏸", await Command("/org"), StringComparison.Ordinal);
        Assert.Contains("ops.calendario", await Command("/pausa"), StringComparison.Ordinal);
        Assert.Contains("riattivato", await Command("/riprendi calendario"), StringComparison.Ordinal);
        Assert.False(_h.Pause.IsPaused("personale", "ops.calendario"));
        Assert.Contains("Non conosco", await Command("/pausa fantasma"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Oggi_gira_un_task_al_calendario()
    {
        await Command("/oggi");
        var task = Assert.Single(await ToAgents());
        Assert.Equal(BusAddress.Agent("ops.calendario"), task.To);
        Assert.Contains("agenda di oggi", task.Payload.GetProperty("testo").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void La_pausa_sopravvive_al_riavvio_e_un_file_illeggibile_ferma_tutto()
    {
        var file = Path.Combine(_h.Directory, "pause2.json");
        var first = new FilePauseSwitch(file);
        first.Pause("personale", "ops.calendario", "ceo");
        first.PauseAll("ceo");

        var again = new FilePauseSwitch(file);
        Assert.True(again.IsAllPaused);
        Assert.Equal(["personale/ops.calendario"], again.PausedAgents);

        again.ResumeAll("ceo");
        Assert.False(new FilePauseSwitch(file).IsPaused("personale", "ops.calendario"));

        File.WriteAllText(file, "{ non json");
        Assert.True(new FilePauseSwitch(file).IsAllPaused);
    }
}
