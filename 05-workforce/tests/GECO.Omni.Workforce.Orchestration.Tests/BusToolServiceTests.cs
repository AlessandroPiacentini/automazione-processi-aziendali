using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Registry;
using Xunit;
using static GECO.Omni.Workforce.Orchestration.Tests.Harness;

namespace GECO.Omni.Workforce.Orchestration.Tests;

public sealed class BusToolServiceTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private ValueTask<BusToolResult> Run(AgentSession s, string tool, string args = "{}") => _h.Tools.ExecuteAsync(s, tool, J(args));

    private async Task<IReadOnlyList<BusMessage>> Outbound(AddressKind lane) => await _h.Bus.LeaseAsync(lane, 50, TimeSpan.FromMinutes(5));

    // ───────────── identità e schema ─────────────

    [Fact]
    public async Task Una_notifica_parte_con_mittente_tenant_trace_e_trust_della_sessione()
    {
        var s = _h.StartSession(Cal, TrustLevel.ExternalSanitized, trace: "trc_fisso");

        var result = await Run(s, "notify_user", """{"text":"Agenda pronta","priority":"normal","category":"outcome"}""");

        Assert.True(result.Ok, result.Text);
        var m = Assert.Single(await Outbound(AddressKind.User));
        Assert.Equal(MessageType.Notify, m.Type);
        Assert.Equal(BusAddress.Agent("ops.calendario"), m.From);
        Assert.Equal("personale", m.Tenant);
        Assert.Equal("trc_fisso", m.TraceId);
        Assert.Equal(s.SpanId, m.ParentSpanId);
        Assert.NotEqual(s.SpanId, m.SpanId);
        Assert.Equal(TrustLevel.ExternalSanitized, m.Trust);
        Assert.Equal("Agenda pronta", m.Payload.GetProperty("testo").GetString());
    }

    [Theory]
    [InlineData("""{"text":"x","priority":"normal","category":"info","from":"agent:staff.hr"}""")]
    [InlineData("""{"text":"x","priority":"normal","category":"info","tenant":"cliente-beta"}""")]
    [InlineData("""{"text":"x","priority":"normal","category":"info","trust":"internal"}""")]
    [InlineData("""{"text":"x","priority":"altissima","category":"info"}""")]
    [InlineData("""{"text":"","priority":"low","category":"info"}""")]
    [InlineData("""{"priority":"low","category":"info"}""")]
    [InlineData("""{"text":12,"priority":"low","category":"info"}""")]
    public async Task Argomenti_che_tentano_di_scegliere_l_identita_o_fuori_schema_sono_rifiutati(string args)
    {
        var s = _h.StartSession(Cal);

        var result = await Run(s, "notify_user", args);

        Assert.False(result.Ok);
        Assert.Empty(await Outbound(AddressKind.User));
    }

    [Fact]
    public async Task Un_tool_sconosciuto_e_rifiutato_e_gli_argomenti_non_oggetto_pure()
    {
        var s = _h.StartSession(Cal);
        Assert.False((await Run(s, "format_disk")).Ok);
        Assert.False((await _h.Tools.ExecuteAsync(s, "notify_user", J("[1]"))).Ok);
        Assert.False((await _h.Tools.ExecuteAsync(s, "notify_user", J("\"testo\""))).Ok);
    }

    [Fact]
    public async Task Un_testo_enorme_e_rifiutato_dallo_schema()
    {
        var s = _h.StartSession(Cal);
        var args = JsonSerializer.Serialize(new { text = new string('x', 4001), priority = "low", category = "info" });
        Assert.False((await Run(s, "notify_user", args)).Ok);
    }

    // ───────────── urgenti ─────────────

    [Fact]
    public async Task Le_notifiche_urgenti_hanno_un_tetto_orario_per_agente()
    {
        var s = _h.StartSession(Cal);
        const string urgent = """{"text":"subito","priority":"urgent","category":"alert"}""";

        for (var i = 0; i < 5; i++)
            Assert.True((await Run(s, "notify_user", urgent)).Ok);
        var sixth = await Run(s, "notify_user", urgent);
        Assert.False(sixth.Ok);
        Assert.Contains("urgenti", sixth.Text, StringComparison.Ordinal);
        Assert.True((await Run(s, "notify_user", """{"text":"normale","priority":"normal","category":"info"}""")).Ok);

        _h.Clock.Advance(TimeSpan.FromMinutes(61));
        Assert.True((await Run(s, "notify_user", urgent)).Ok);
    }

    // ───────────── domande ─────────────

    [Fact]
    public async Task Una_domanda_resta_aperta_con_scadenza_e_on_expire()
    {
        var s = _h.StartSession(Cal);

        var result = await Run(s, "ask_user", """{"domanda":"Alle 15 o alle 16?","opzioni":["15","16"],"scadenza":"30m","on_expire":"default_action","default":"15"}""");

        Assert.True(result.Ok, result.Text);
        var m = Assert.Single(await Outbound(AddressKind.User));
        Assert.Equal(MessageType.Ask, m.Type);
        Assert.Equal(T0.AddMinutes(30), m.ExpiresAt);
        Assert.Equal(ExpiryAction.DefaultAction, m.OnExpire);
        Assert.StartsWith("thr_", m.CorrelationId, StringComparison.Ordinal);
        Assert.Contains(m.CorrelationId!, result.Text, StringComparison.Ordinal);
        Assert.Equal("15", m.Payload.GetProperty("default").GetString());
        Assert.Equal(2, m.Payload.GetProperty("opzioni").GetArrayLength());
        Assert.Equal(m.Id, (await _h.Bus.FindOpenRequestAsync(m.CorrelationId!))!.Id);
    }

    [Fact]
    public async Task Senza_scadenza_la_domanda_dura_quattro_ore()
    {
        var s = _h.StartSession(Cal);
        await Run(s, "ask_user", """{"domanda":"Va bene?"}""");
        var m = Assert.Single(await Outbound(AddressKind.User));
        Assert.Equal(T0.AddHours(4), m.ExpiresAt);
        Assert.Equal(ExpiryAction.Skip, m.OnExpire);
    }

    [Theory]
    [InlineData("""{"domanda":"x","on_expire":"default_action"}""")]
    [InlineData("""{"domanda":"x","scadenza":"8d"}""")]
    [InlineData("""{"domanda":"x","scadenza":"0m"}""")]
    [InlineData("""{"domanda":"x","scadenza":"domani"}""")]
    [InlineData("""{"domanda":"x","opzioni":["a","b","c","d","e","f","g"]}""")]
    public async Task Domande_senza_default_scadenze_assurde_o_troppe_opzioni_sono_rifiutate(string args)
    {
        var s = _h.StartSession(Cal);
        Assert.False((await Run(s, "ask_user", args)).Ok);
        Assert.Empty(await Outbound(AddressKind.User));
    }

    [Fact]
    public async Task La_risposta_del_ceo_arriva_con_get_pending_una_volta_sola()
    {
        var s = _h.StartSession(Cal);
        await Run(s, "ask_user", """{"domanda":"Quale?"}""");
        var ask = (await Outbound(AddressKind.User)).Single();
        Assert.Equal("Nessuna risposta in arrivo.", (await Run(s, "get_pending")).Text);

        var answer = new BusMessage(Ids.New("msg"), ask.TraceId, Ids.New("spn"), ask.SpanId, ask.CorrelationId, "personale", BusAddress.User, BusAddress.Agent("ops.calendario"),
            MessageType.Answer, NotificationPriority.Normal, TrustLevel.Internal, J("""{"risposta":"alle 16"}"""), null, null, null, T0);
        Assert.True((await _h.Bus.PublishAsync(answer)).Accepted);

        var first = await Run(s, "get_pending");
        Assert.True(first.Ok);
        Assert.Contains("alle 16", first.Text, StringComparison.Ordinal);
        Assert.Contains("\"risposta\"", first.Text, StringComparison.Ordinal);
        Assert.Contains(ask.CorrelationId!, first.Text, StringComparison.Ordinal);
        Assert.Equal("Nessuna risposta in arrivo.", (await Run(s, "get_pending")).Text);
    }

    [Fact]
    public async Task Un_agente_non_legge_le_risposte_di_un_altro()
    {
        var mine = _h.StartSession(Cal);
        var other = _h.StartSession(Mgr);
        await Run(mine, "ask_user", """{"domanda":"Quale?"}""");
        var ask = (await Outbound(AddressKind.User)).Single();
        await _h.Bus.PublishAsync(new BusMessage(Ids.New("msg"), ask.TraceId, Ids.New("spn"), null, ask.CorrelationId, "personale", BusAddress.User, BusAddress.Agent("ops.calendario"),
            MessageType.Answer, NotificationPriority.Normal, TrustLevel.Internal, J("""{"risposta":"x"}"""), null, null, null, T0));

        Assert.Equal("Nessuna risposta in arrivo.", (await Run(other, "get_pending")).Text);
        Assert.Contains("risposta", (await Run(mine, "get_pending")).Text, StringComparison.Ordinal);
    }

    // ───────────── approvazioni ─────────────

    private const string Move = """{"calendar_id":"c1","uid":"e1","start":"2026-11-18T15:00:00"}""";

    private static string ApprovalArgs(string args = Move, string tool = "mcp__geco-calendar__calendar_update_event") =>
        $$"""{"tool":"{{tool}}","args":{{args}},"anteprima":"Sposta la call con Rossi da giovedì 14:00 a 15:00","motivazione":"Il CEO ha chiesto di spostarla"}""";

    [Fact]
    public async Task Una_richiesta_di_approvazione_registra_l_hash_degli_argomenti_e_mostra_al_ceo_quelli_veri()
    {
        var s = _h.StartSession(Cal);

        var result = await Run(s, "request_approval", ApprovalArgs());

        Assert.True(result.Ok, result.Text);
        var m = Assert.Single(await Outbound(AddressKind.User));
        Assert.Equal(MessageType.ApprovalRequest, m.Type);
        Assert.Equal(T0.AddHours(2), m.ExpiresAt);
        Assert.Equal(ExpiryAction.Skip, m.OnExpire);
        Assert.Equal("calendar.move_with_guests", m.Payload.GetProperty("capability").GetString());
        Assert.Equal("alto", m.Payload.GetProperty("rischio").GetString());
        Assert.Equal("e1", m.Payload.GetProperty("azione").GetProperty("args").GetProperty("uid").GetString());
        Assert.Contains("Sposta la call", m.Payload.GetProperty("anteprima").GetString(), StringComparison.Ordinal);
        Assert.Equal("Il CEO ha chiesto di spostarla", m.Decision!.Rationale);

        var record = (await _h.Approvals.GetAsync(m.CorrelationId!))!;
        Assert.Equal(ApprovalStatus.Pending, record.Status);
        Assert.Equal(ToolCallHasher.Hash(J(Move)), record.ArgumentsHash);
        Assert.Equal("mcp__geco-calendar__calendar_update_event", record.ToolName);
        Assert.Equal(m.Payload.GetProperty("azione").GetProperty("argsHash").GetString(), record.ArgumentsHash);
    }

    [Fact]
    public async Task Non_si_chiede_l_approvazione_per_cio_che_passa_senza_o_non_e_permesso()
    {
        var s = _h.StartSession(Cal);

        var noNeed = await Run(s, "request_approval", ApprovalArgs("""{"from":"2026-11-18","to":"2026-11-19"}""", "mcp__geco-calendar__calendar_list_events"));
        var notPermitted = await Run(s, "request_approval", ApprovalArgs("""{"command":"rm -rf /"}""", "Bash"));
        var unknown = await Run(s, "request_approval", ApprovalArgs("{}", "mcp__pay__send"));

        Assert.False(noNeed.Ok);
        Assert.Contains("non richiede", noNeed.Text, StringComparison.Ordinal);
        Assert.False(notPermitted.Ok);
        Assert.False(unknown.Ok);
        Assert.Empty(await Outbound(AddressKind.User));
        Assert.Empty(await _h.Bus.ListOpenRequestsAsync("personale"));
    }

    [Fact]
    public async Task L_intero_percorso_richiesta_decisione_get_pending_e_poi_la_tool_call_passa_una_volta()
    {
        var s = _h.StartSession(Cal);
        const string tool = "mcp__geco-calendar__calendar_update_event";

        // prima: bloccata
        Assert.Equal(ToolCallVerdict.Deny, (await _h.Policy.EvaluateToolCallAsync(new ToolCallRequest(Cal, s.SessionId, tool, J(Move), null))).Verdict);

        await Run(s, "request_approval", ApprovalArgs());
        var request = (await Outbound(AddressKind.User)).Single();
        var thread = request.CorrelationId!;

        // il CEO approva: lo store decide, il bus recapita l'esito all'agente
        Assert.True(await _h.Approvals.DecideAsync(thread, ApprovalStatus.Approved, "ceo", null, T0.AddMinutes(1)));
        var result = new BusMessage(Ids.New("msg"), request.TraceId, Ids.New("spn"), request.SpanId, thread, "personale", BusAddress.User, BusAddress.Agent("ops.calendario"),
            MessageType.ApprovalResult, NotificationPriority.Normal, TrustLevel.Internal, J("""{"esito":"approvato"}"""), null, null, null, T0);
        Assert.True((await _h.Bus.PublishAsync(result)).Accepted);

        var pending = await Run(s, "get_pending");
        Assert.Contains("approvazione", pending.Text, StringComparison.Ordinal);
        Assert.Contains("approvato", pending.Text, StringComparison.Ordinal);

        // argomenti diversi: ancora bloccata
        Assert.Equal(ToolCallVerdict.Deny, (await _h.Policy.EvaluateToolCallAsync(new ToolCallRequest(Cal, s.SessionId, tool, J("""{"calendar_id":"c1","uid":"e1","start":"2026-11-18T19:00:00"}"""), null))).Verdict);
        // esatti: passa, una volta sola
        Assert.Equal(ToolCallVerdict.Allow, (await _h.Policy.EvaluateToolCallAsync(new ToolCallRequest(Cal, s.SessionId, tool, J(Move), null))).Verdict);
        Assert.Equal(ToolCallVerdict.Deny, (await _h.Policy.EvaluateToolCallAsync(new ToolCallRequest(Cal, s.SessionId, tool, J(Move), null))).Verdict);
    }

    [Fact]
    public async Task Una_risposta_tardiva_a_una_richiesta_scaduta_non_passa()
    {
        var s = _h.StartSession(Cal);
        await Run(s, "request_approval", ApprovalArgs());
        var request = (await Outbound(AddressKind.User)).Single();

        _h.Clock.Advance(TimeSpan.FromHours(3));
        var expired = await _h.Bus.CloseExpiredAsync(_h.Clock.GetUtcNow());
        Assert.Equal(request.Id, Assert.Single(expired).Id);

        var late = new BusMessage(Ids.New("msg"), request.TraceId, Ids.New("spn"), null, request.CorrelationId, "personale", BusAddress.User, BusAddress.Agent("ops.calendario"),
            MessageType.ApprovalResult, NotificationPriority.Normal, TrustLevel.Internal, J("""{"esito":"approvato"}"""), null, null, null, _h.Clock.GetUtcNow());
        Assert.False((await _h.Bus.PublishAsync(late)).Accepted);
        Assert.False(await _h.Approvals.DecideAsync(request.CorrelationId!, ApprovalStatus.Approved, "ceo", null, _h.Clock.GetUtcNow()));
    }

    [Fact]
    public async Task Anche_con_input_esterni_l_ispezione_chiede_approvazione_per_un_azione_rischiosa_consentita()
    {
        // ops.calendario ha create_with_guests già «con approvazione»; qui conta che la sessione esterna non l'abbassi
        var s = _h.StartSession(Cal, TrustLevel.ExternalSanitized);
        var result = await Run(s, "request_approval", ApprovalArgs("""{"title":"x","attendees":["a@b.it"]}""", "mcp__geco-calendar__calendar_create_event"));
        Assert.True(result.Ok, result.Text);
        Assert.Equal(TrustLevel.ExternalSanitized, (await Outbound(AddressKind.User)).Single().Trust);
    }

    // ───────────── chiusura del task ─────────────

    [Fact]
    public async Task Completare_pubblica_l_esito_al_committente_con_la_motivazione_e_registra_l_esito()
    {
        var taskId = await _h.QueueTaskAsync(Cal);
        var s = _h.StartSession(Cal, taskMessageId: taskId);

        var result = await Run(s, "complete_task", """{"esito":"Call spostata alle 15","motivazione":"Approvato dal CEO, evento aggiornato","artefatti":["evento e1"]}""");

        Assert.True(result.Ok, result.Text);
        var m = Assert.Single(await Outbound(AddressKind.User), x => x.Type == MessageType.Complete);
        Assert.Equal("Call spostata alle 15", m.Payload.GetProperty("esito").GetString());
        Assert.Equal("Approvato dal CEO, evento aggiornato", m.Decision!.Rationale);
        Assert.Contains(taskId, m.Decision.InputRefs);
        var outcome = _h.Outcomes.Take(s.SessionId)!;
        Assert.True(outcome.Completed);
        Assert.Equal("Call spostata alle 15", outcome.Summary);
    }

    [Fact]
    public async Task Un_task_non_si_chiude_due_volte_e_senza_motivazione_valida_non_si_chiude()
    {
        var s = _h.StartSession(Cal);

        Assert.False((await Run(s, "complete_task", """{"esito":"fatto","motivazione":"corta"}""")).Ok);
        Assert.True((await Run(s, "complete_task", """{"esito":"fatto","motivazione":"motivazione abbastanza lunga"}""")).Ok);
        Assert.False((await Run(s, "complete_task", """{"esito":"di nuovo","motivazione":"motivazione abbastanza lunga"}""")).Ok);
        Assert.False((await Run(s, "fail_task", """{"errore":"boh","recuperabile":false}""")).Ok);
    }

    [Fact]
    public async Task Il_fallimento_si_registra_con_la_recuperabilita()
    {
        var s = _h.StartSession(Cal);

        Assert.True((await Run(s, "fail_task", """{"errore":"Calendario irraggiungibile","recuperabile":true}""")).Ok);

        var outcome = _h.Outcomes.Take(s.SessionId)!;
        Assert.False(outcome.Completed);
        Assert.True(outcome.Recoverable);
        Assert.Null(_h.Outcomes.Take(s.SessionId));
        var m = Assert.Single(await Outbound(AddressKind.User), x => x.Type == MessageType.Fail);
        Assert.True(m.Payload.GetProperty("recuperabile").GetBoolean());
    }

    [Fact]
    public async Task L_avanzamento_va_al_committente_e_senza_task_al_ceo()
    {
        var s = _h.StartSession(Cal);
        Assert.True((await Run(s, "report_progress", """{"stato":"leggo l'agenda","percentuale":40,"prossimi_passi":"cerco conflitti"}""")).Ok);
        var m = Assert.Single(await Outbound(AddressKind.User));
        Assert.Equal(MessageType.Progress, m.Type);
        Assert.Equal(40, m.Payload.GetProperty("percentuale").GetInt32());
        Assert.False((await Run(s, "report_progress", """{"stato":"x","percentuale":101}""")).Ok);
    }

    [Fact]
    public async Task Un_responsabile_non_chiude_il_compito_finche_ha_deleghe_senza_esito()
    {
        var mgr = _h.StartSession(Mgr);
        Assert.True((await Run(mgr, "delegate_task", """{"a":"ops.calendario","titolo":"Briefing","descrizione":"Prepara il briefing","motivazione":"È la sua mansione"}""")).Ok);

        var refused = await Run(mgr, "complete_task", """{"esito":"fatto","motivazione":"motivazione abbastanza lunga"}""");
        Assert.False(refused.Ok);
        Assert.Contains("deleghe", refused.Text);
    }

    [Fact]
    public async Task Un_task_delegato_porta_l_esito_al_delegante_e_non_al_ceo()
    {
        // il manager delega a ops.calendario; l'esito deve tornare al manager
        var mgr = _h.StartSession(Mgr);
        var delegated = await Run(mgr, "delegate_task", """{"a":"ops.calendario","titolo":"Briefing","descrizione":"Prepara il briefing","motivazione":"È la sua mansione"}""");
        Assert.True(delegated.Ok, delegated.Text);
        var work = Assert.Single(await Outbound(AddressKind.Agent));
        Assert.Equal(MessageType.Delegate, work.Type);
        Assert.Equal(BusAddress.Agent("mgr.operations"), work.From);

        var s = _h.StartSession(Cal, taskMessageId: work.Id);
        Assert.True((await Run(s, "complete_task", """{"esito":"Briefing pronto","motivazione":"Agenda letta e riassunta"}""")).Ok);

        var back = Assert.Single(await Outbound(AddressKind.Agent));
        Assert.Equal(MessageType.Complete, back.Type);
        Assert.Equal(BusAddress.Agent("mgr.operations"), back.To);
        Assert.Empty(await Outbound(AddressKind.User));
    }

    // ───────────── gerarchia ─────────────

    [Fact]
    public async Task L_escalation_sale_al_responsabile_e_senza_responsabile_al_ceo()
    {
        Assert.True((await Run(_h.StartSession(Cal), "escalate", """{"motivo":"Due eventi in conflitto che non so risolvere","cosa_serve":"Decidere quale tenere"}""")).Ok);
        var up = Assert.Single(await Outbound(AddressKind.Agent));
        Assert.Equal(BusAddress.Agent("mgr.operations"), up.To);
        Assert.Equal(MessageType.Escalate, up.Type);

        Assert.True((await Run(_h.StartSession(Dir), "escalate", """{"motivo":"Serve una decisione del CEO su una priorità","cosa_serve":"Priorità"}""")).Ok);
        Assert.Equal(MessageType.Escalate, Assert.Single(await Outbound(AddressKind.User)).Type);
    }

    [Fact]
    public async Task Un_operativo_non_puo_delegare_perche_il_manifest_non_gli_da_il_permesso()
    {
        var result = await Run(_h.StartSession(Cal), "delegate_task", """{"a":"mgr.operations","titolo":"x","descrizione":"y","motivazione":"motivazione lunga abbastanza"}""");
        Assert.False(result.Ok);
        Assert.Empty(await Outbound(AddressKind.Agent));
    }

    [Fact]
    public async Task Un_manager_delega_solo_ai_propri_riporti_diretti()
    {
        var mgr = _h.StartSession(Mgr);
        var direct = await Run(mgr, "delegate_task", """{"a":"ops.calendario","titolo":"x","descrizione":"y","motivazione":"motivazione lunga abbastanza"}""");
        var up = await Run(mgr, "delegate_task", """{"a":"dir.generale","titolo":"x","descrizione":"y","motivazione":"motivazione lunga abbastanza"}""");

        Assert.True(direct.Ok, direct.Text);
        Assert.False(up.Ok);
        Assert.Contains("ORG-1", up.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task I_messaggi_laterali_senza_permesso_o_relazione_sono_rifiutati()
    {
        var result = await Run(_h.StartSession(Cal), "send_to_agent", """{"a":"mgr.operations","testo":"ciao"}""");
        Assert.False(result.Ok);
    }

    // ───────────── policy e audit ─────────────

    [Fact]
    public async Task Non_si_chiede_l_approvazione_di_argomenti_che_il_ceo_non_puo_leggere_per_intero()
    {
        var s = _h.StartSession(Cal);
        var big = JsonSerializer.Serialize(new { calendar_id = "c1", uid = "e1", note = new string('x', 2000) });

        var result = await Run(s, "request_approval", ApprovalArgs(big));

        Assert.False(result.Ok);
        Assert.Contains("troppo lunghi", result.Text, StringComparison.Ordinal);
        Assert.Empty(await _h.Bus.ListOpenRequestsAsync("personale"));
    }

    [Fact]
    public async Task Un_agente_non_puo_tempestare_il_ceo_di_richieste()
    {
        var s = _h.StartSession(Cal);
        for (var i = 0; i < 5; i++)
            Assert.True((await Run(s, "ask_user", """{"domanda":"Ancora una?"}""")).Ok);

        var sixth = await Run(s, "ask_user", """{"domanda":"Ancora una?"}""");
        var approval = await Run(s, "request_approval", ApprovalArgs());

        Assert.False(sixth.Ok);
        Assert.Contains("richieste aperte", sixth.Text, StringComparison.Ordinal);
        Assert.False(approval.Ok);
        Assert.Equal(5, (await _h.Bus.ListOpenRequestsAsync("personale")).Count);
    }

    [Fact]
    public async Task Un_altra_sessione_dello_stesso_agente_non_legge_le_risposte_di_un_thread_non_suo()
    {
        var a = _h.StartSession(Cal);
        var b = _h.StartSession(Cal);
        await Run(a, "ask_user", """{"domanda":"Quale?"}""");
        var ask = (await Outbound(AddressKind.User)).Single();
        await _h.Bus.PublishAsync(new BusMessage(Ids.New("msg"), ask.TraceId, Ids.New("spn"), null, ask.CorrelationId, "personale", BusAddress.User, BusAddress.Agent("ops.calendario"),
            MessageType.Answer, NotificationPriority.Normal, TrustLevel.Internal, J("""{"risposta":"16"}"""), null, null, null, T0));

        Assert.Equal("Nessuna risposta in arrivo.", (await Run(b, "get_pending")).Text);   // sessione di un altro thread: non le toglie
        Assert.Contains("16", (await Run(a, "get_pending")).Text, StringComparison.Ordinal); // il thread giusto la trova ancora
    }

    [Fact]
    public async Task Un_agente_sospeso_perde_anche_i_tool_del_bus()
    {
        var m = _h.Registry.FindManifest("personale", "ops.calendario")!;
        var node = JsonSerializer.SerializeToNode(m)!.AsObject();
        node["stato"] = "sospeso";
        using var other = new Harness();
        var suspended = new ManifestRegistryProbe(other, node.Deserialize<Registry.AgentManifest>()!);
        Assert.False((await suspended.Notify()).Ok);
    }

    [Fact]
    public async Task Ogni_chiamata_e_in_audit_con_la_trace_della_sessione()
    {
        var s = _h.StartSession(Cal, trace: "trc_audit");
        await Run(s, "notify_user", """{"text":"ciao","priority":"low","category":"info"}""");
        await Run(s, "notify_user", """{"text":"x","priority":"normal","category":"info","from":"agent:staff.hr"}""");

        var events = await _h.Audit.GetTraceAsync("personale", "trc_audit");

        Assert.Contains(events, e => e.Event.Type == AuditEventTypes.ToolAllowed && e.Event.SubjectId == "mcp__geco-bus__notify_user");
        Assert.Contains(events, e => e.Event.Type == AuditEventTypes.MessageSent);
        Assert.True((await _h.Audit.VerifyAsync("personale")).Intact);
    }

    [Fact]
    public async Task Il_budget_esaurito_ferma_i_tool_di_lavoro_ma_non_chiudere_il_task()
    {
        await _h.Budget.RecordAsync(Cal, new TokenUsage(160_000, 150_000, 0, 0), T0);
        var s = _h.StartSession(Cal);

        Assert.True((await Run(s, "complete_task", """{"esito":"Budget finito","motivazione":"Mi fermo per il tetto giornaliero"}""")).Ok);
        Assert.True((await Run(s, "notify_user", """{"text":"Budget esaurito","priority":"normal","category":"alert"}""")).Ok);
    }
}

/// <summary>Un servizio dei tool costruito su un registro con un solo agente in uno stato diverso.</summary>
internal sealed class ManifestRegistryProbe
{
    private readonly Harness _h;
    private readonly Registry.AgentManifest _manifest;

    public ManifestRegistryProbe(Harness h, Registry.AgentManifest manifest)
    {
        _h = h;
        _manifest = manifest;
    }

    public async ValueTask<BusToolResult> Notify()
    {
        var registry = new Registry.ManifestRegistry([_manifest]);
        var policy = new GECO.Omni.Workforce.Policy.PolicyEngine(registry, _h.Org.Catalog, _h.Approvals, _h.Budget, _h.Audit, _h.Sessions, _h.Clock);
        var tools = new BusToolService(policy, policy, _h.Bus, registry, _h.Approvals, _h.Outcomes, _h.Clock);
        var s = _h.StartSession(Harness.Cal);
        return await tools.ExecuteAsync(s, "notify_user", Harness.J("""{"text":"x","priority":"low","category":"info"}"""));
    }
}
