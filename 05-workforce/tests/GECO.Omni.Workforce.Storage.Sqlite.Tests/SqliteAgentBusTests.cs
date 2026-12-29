using GECO.Omni.Workforce;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GECO.Omni.Workforce.Storage.Sqlite.Tests;

public sealed class SqliteAgentBusTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-bus-" + Guid.NewGuid().ToString("N"));
    private readonly TestClock _clock = new(Msgs.T0);
    private readonly PermissiveMessagePolicy _policy = new();
    private readonly RecordingAudit _audit = new();
    private readonly List<SqliteAgentBus> _open = [];

    private string File_ => Path.Combine(_dir, "bus.db");

    private SqliteAgentBus Bus(int maxAttempts = 3)
    {
        var bus = new SqliteAgentBus(File_, _policy, _audit, _clock, maxAttempts);
        _open.Add(bus);
        return bus;
    }

    public void Dispose()
    {
        foreach (var b in _open) b.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    [Fact]
    public async Task Un_messaggio_accodato_sopravvive_al_riavvio()
    {
        var bus = Bus();
        Assert.True((await bus.PublishAsync(Msgs.Make("msg_1"))).Accepted);
        bus.Dispose();

        var reopened = Bus();
        var leased = await reopened.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1));
        Assert.Equal("msg_1", Assert.Single(leased).Id);
    }

    [Fact]
    public async Task Lo_stesso_id_non_si_accoda_due_volte()
    {
        var bus = Bus();
        await bus.PublishAsync(Msgs.Make("msg_1"));
        Assert.True((await bus.PublishAsync(Msgs.Make("msg_1"))).Accepted);

        Assert.Single(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));
        Assert.Single(_audit.Events, e => e.Type == AuditEventTypes.MessageSent);
    }

    [Fact]
    public async Task Un_messaggio_che_la_policy_rifiuta_non_entra_in_coda_ed_e_in_audit()
    {
        var bus = Bus();
        _policy.RejectReason = "ORG-1: non è un tuo riporto";

        var result = await bus.PublishAsync(Msgs.Make("msg_1"));

        Assert.False(result.Accepted);
        Assert.Contains("ORG-1", result.Reason, StringComparison.Ordinal);
        Assert.Empty(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));
        Assert.Null(await bus.GetAsync("msg_1"));
        var rejected = Assert.Single(_audit.Events);
        Assert.Equal(AuditEventTypes.MessageRejected, rejected.Type);
    }

    [Fact]
    public async Task Se_l_audit_non_scrive_il_messaggio_non_resta_in_coda_e_l_errore_arriva_a_chi_pubblica()
    {
        var bus = Bus();
        _audit.Fail = true;

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await bus.PublishAsync(Msgs.Make("msg_1")));

        _audit.Fail = false;
        Assert.Null(await bus.GetAsync("msg_1"));
        Assert.Empty(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task Le_corsie_sono_separate_e_l_urgente_passa_per_primo_poi_in_ordine_di_arrivo()
    {
        var bus = Bus();
        await bus.PublishAsync(Msgs.Make("msg_a", priority: NotificationPriority.Normal));
        await bus.PublishAsync(Msgs.Make("msg_b", priority: NotificationPriority.Low));
        await bus.PublishAsync(Msgs.Make("msg_c", priority: NotificationPriority.Urgent));
        await bus.PublishAsync(Msgs.Make("msg_d", priority: NotificationPriority.Normal));
        await bus.PublishAsync(Msgs.Make("msg_t", from: "user", to: "agent:ops.calendario", type: MessageType.Task));

        var user = await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1));
        Assert.Equal(["msg_c", "msg_a", "msg_d", "msg_b"], user.Select(m => m.Id));
        Assert.Equal("msg_t", Assert.Single(await bus.LeaseAsync(AddressKind.Agent, 10, TimeSpan.FromMinutes(1))).Id);
    }

    [Fact]
    public async Task Un_messaggio_in_lease_non_va_a_un_secondo_consumatore_ma_dopo_la_scadenza_rientra()
    {
        var bus = Bus();
        await bus.PublishAsync(Msgs.Make("msg_1"));

        Assert.Single(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));
        Assert.Empty(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));

        _clock.Advance(TimeSpan.FromMinutes(2)); // il consumatore è morto senza confermare
        Assert.Single(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task Dopo_la_conferma_non_si_riconsegna_e_la_consegna_e_in_audit()
    {
        var bus = Bus();
        await bus.PublishAsync(Msgs.Make("msg_1"));
        await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1));

        await bus.AckAsync("msg_1");
        _clock.Advance(TimeSpan.FromHours(1));

        Assert.Empty(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));
        Assert.Contains(_audit.Events, e => e.Type == AuditEventTypes.MessageDelivered);
        await bus.AckAsync("msg_1"); // una seconda conferma non fa nulla e non lancia
        Assert.Single(_audit.Events, e => e.Type == AuditEventTypes.MessageDelivered);
    }

    [Fact]
    public async Task Un_nack_rimette_in_coda_e_dopo_i_tentativi_massimi_finisce_in_dead_letter()
    {
        var bus = Bus(maxAttempts: 3);
        await bus.PublishAsync(Msgs.Make("msg_1"));

        for (var i = 1; i <= 2; i++)
        {
            await bus.LeaseAsync(AddressKind.User, 1, TimeSpan.FromMinutes(1));
            var failure = await bus.NackAsync("msg_1", "Telegram 502");
            Assert.False(failure.DeadLettered);
            Assert.Equal(i, failure.Attempts);
        }

        await bus.LeaseAsync(AddressKind.User, 1, TimeSpan.FromMinutes(1));
        var last = await bus.NackAsync("msg_1", "Telegram 502");

        Assert.True(last.DeadLettered);
        Assert.Equal(3, last.Attempts);
        Assert.Empty(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));
        Assert.Contains(_audit.Events, e => e.Type == AuditEventTypes.MessageDeadLettered);
    }

    [Fact]
    public async Task Un_consumatore_che_muore_ripetutamente_porta_il_messaggio_in_dead_letter()
    {
        var bus = Bus(maxAttempts: 2);
        await bus.PublishAsync(Msgs.Make("msg_1"));

        for (var i = 0; i < 2; i++)
        {
            Assert.Single(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));
            _clock.Advance(TimeSpan.FromMinutes(2));
        }

        Assert.Empty(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));
        Assert.Contains(_audit.Events, e => e.Type == AuditEventTypes.MessageDeadLettered);
    }

    [Fact]
    public async Task Due_consumatori_concorrenti_non_prendono_lo_stesso_messaggio()
    {
        var bus = Bus();
        for (var i = 0; i < 30; i++)
            await bus.PublishAsync(Msgs.Make("msg_" + i));

        var batches = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(async () =>
            await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)))).ToArray());

        var ids = batches.SelectMany(b => b).Select(m => m.Id).ToList();
        Assert.Equal(30, ids.Count);
        Assert.Equal(30, ids.Distinct().Count());
    }

    private static BusMessage Ask(string id, string correlation, DateTimeOffset expires, string tenant = "personale") =>
        Msgs.Make(id, type: MessageType.Ask, correlation: correlation, expires: expires, onExpire: ExpiryAction.Skip, tenant: tenant);

    [Fact]
    public async Task Una_domanda_resta_aperta_finche_non_arriva_la_risposta_e_la_seconda_risposta_e_rifiutata()
    {
        var bus = Bus();
        await bus.PublishAsync(Ask("msg_q", "thr_1", Msgs.T0.AddHours(2)));
        Assert.Equal("msg_q", (await bus.FindOpenRequestAsync("thr_1"))!.Id);
        Assert.Single(await bus.ListOpenRequestsAsync("personale"));
        Assert.Empty(await bus.ListOpenRequestsAsync("cliente-beta"));

        var answer = Msgs.Make("msg_a1", from: "user", to: "agent:ops.calendario", type: MessageType.Answer, correlation: "thr_1");
        Assert.True((await bus.PublishAsync(answer)).Accepted);
        Assert.Null(await bus.FindOpenRequestAsync("thr_1"));

        var second = await bus.PublishAsync(answer with { Id = "msg_a2" });
        Assert.False(second.Accepted);
        Assert.Contains("richiesta aperta", second.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Una_risposta_senza_domanda_o_di_un_altro_tenant_e_rifiutata()
    {
        var bus = Bus();
        await bus.PublishAsync(Ask("msg_q", "thr_1", Msgs.T0.AddHours(2)));

        Assert.False((await bus.PublishAsync(Msgs.Make("msg_a", from: "user", to: "agent:ops.calendario", type: MessageType.Answer, correlation: "thr_nessuna"))).Accepted);
        Assert.False((await bus.PublishAsync(Msgs.Make("msg_b", from: "user", to: "agent:cons.x.pm", type: MessageType.Answer, correlation: "thr_1", tenant: "cliente-beta"))).Accepted);
        Assert.NotNull(await bus.FindOpenRequestAsync("thr_1"));
    }

    [Fact]
    public async Task Le_domande_scadute_si_chiudono_una_volta_sola_e_la_risposta_tardiva_non_passa()
    {
        var bus = Bus();
        await bus.PublishAsync(Ask("msg_q1", "thr_1", Msgs.T0.AddHours(1)));
        await bus.PublishAsync(Ask("msg_q2", "thr_2", Msgs.T0.AddHours(5)));

        Assert.Empty(await bus.CloseExpiredAsync(Msgs.T0.AddMinutes(30)));
        var expired = await bus.CloseExpiredAsync(Msgs.T0.AddHours(2));

        Assert.Equal("msg_q1", Assert.Single(expired).Id);
        Assert.Empty(await bus.CloseExpiredAsync(Msgs.T0.AddHours(2)));
        Assert.Contains(_audit.Events, e => e.Type == AuditEventTypes.AskExpired);
        Assert.False((await bus.PublishAsync(Msgs.Make("msg_late", from: "user", to: "agent:ops.calendario", type: MessageType.Answer, correlation: "thr_1"))).Accepted);
        Assert.NotNull(await bus.FindOpenRequestAsync("thr_2"));
    }

    [Fact]
    public async Task Una_richiesta_di_approvazione_scaduta_e_auditata_come_tale()
    {
        var bus = Bus();
        await bus.PublishAsync(Msgs.Make("msg_p", type: MessageType.ApprovalRequest, correlation: "thr_9", expires: Msgs.T0.AddHours(1), onExpire: ExpiryAction.Skip));
        await bus.CloseExpiredAsync(Msgs.T0.AddHours(2));
        Assert.Contains(_audit.Events, e => e.Type == AuditEventTypes.ApprovalExpired);
    }

    [Fact]
    public async Task Le_risposte_a_un_agente_si_leggono_una_volta_sola_e_solo_le_sue()
    {
        var bus = Bus();
        await bus.PublishAsync(Ask("msg_q", "thr_1", Msgs.T0.AddHours(2)));
        await bus.PublishAsync(Msgs.Make("msg_a", from: "user", to: "agent:ops.calendario", type: MessageType.Answer, correlation: "thr_1"));
        var me = new AgentIdentity("ops.calendario", "personale");

        Assert.Empty(await bus.TakeRepliesAsync(new AgentIdentity("ops.dev", "personale")));
        Assert.Empty(await bus.TakeRepliesAsync(new AgentIdentity("ops.calendario", "cliente-beta")));
        Assert.Equal("msg_a", Assert.Single(await bus.TakeRepliesAsync(me)).Id);
        Assert.Empty(await bus.TakeRepliesAsync(me));
    }

    [Fact]
    public async Task Anche_gli_eventi_di_sistema_per_un_agente_si_leggono_con_le_risposte()
    {
        var bus = Bus();
        await bus.PublishAsync(Msgs.Make("msg_e", from: "system:expiry", to: "agent:ops.calendario", type: MessageType.Event, correlation: "thr_1"));
        var me = new AgentIdentity("ops.calendario", "personale");

        Assert.Equal("msg_e", Assert.Single(await bus.TakeRepliesAsync(me)).Id);
        Assert.Empty(await bus.TakeRepliesAsync(me));
    }

    [Fact]
    public async Task Un_messaggio_rimandato_non_conta_come_tentativo_e_non_torna_prima_del_momento_indicato()
    {
        var bus = Bus(maxAttempts: 2);
        await bus.PublishAsync(Msgs.Make("msg_1"));

        for (var i = 0; i < 5; i++) // molte più volte dei tentativi massimi: il rinvio non consuma tentativi
        {
            Assert.Single(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));
            await bus.DeferAsync("msg_1", _clock.GetUtcNow().AddHours(1));
            Assert.Empty(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));
            _clock.Advance(TimeSpan.FromHours(1));
        }

        Assert.Single(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));
        Assert.DoesNotContain(_audit.Events, e => e.Type == AuditEventTypes.MessageDeadLettered);
    }

    [Fact]
    public async Task Rimandare_un_messaggio_non_preso_o_gia_confermato_non_fa_nulla()
    {
        var bus = Bus();
        await bus.PublishAsync(Msgs.Make("msg_1"));
        await bus.DeferAsync("msg_1", _clock.GetUtcNow().AddHours(5)); // non è in lease: ignorato
        Assert.Single(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));
        await bus.AckAsync("msg_1");
        await bus.DeferAsync("msg_1", _clock.GetUtcNow().AddHours(5));
        _clock.Advance(TimeSpan.FromHours(6));
        Assert.Empty(await bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task La_richiesta_si_ritrova_anche_dopo_la_risposta_o_la_scadenza()
    {
        var bus = Bus();
        await bus.PublishAsync(Ask("msg_q1", "thr_1", Msgs.T0.AddHours(1)));
        await bus.PublishAsync(Msgs.Make("msg_a", from: "user", to: "agent:ops.calendario", type: MessageType.Answer, correlation: "thr_1"));
        await bus.PublishAsync(Ask("msg_q2", "thr_2", Msgs.T0.AddHours(1)));
        await bus.CloseExpiredAsync(Msgs.T0.AddHours(2));

        Assert.Null(await bus.FindOpenRequestAsync("thr_1"));
        Assert.Equal("msg_q1", (await bus.FindRequestAsync("thr_1"))!.Id);
        Assert.Equal("msg_q2", (await bus.FindRequestAsync("thr_2"))!.Id);
        Assert.Null(await bus.FindRequestAsync("thr_nessuno"));
    }

    [Fact]
    public async Task La_trace_raccoglie_i_messaggi_in_ordine()
    {
        var bus = Bus();
        await bus.PublishAsync(Msgs.Make("msg_1", trace: "trc_x"));
        await bus.PublishAsync(Msgs.Make("msg_2", trace: "trc_y"));
        await bus.PublishAsync(Msgs.Make("msg_3", trace: "trc_x"));

        Assert.Equal(["msg_1", "msg_3"], (await bus.GetTraceAsync("trc_x")).Select(m => m.Id));
    }

    [Fact]
    public async Task Il_messaggio_si_rilegge_identico_comprese_decisione_scadenza_e_payload()
    {
        var bus = Bus();
        var original = Msgs.Make("msg_p", type: MessageType.ApprovalRequest, correlation: "thr_9", expires: Msgs.T0.AddHours(1), onExpire: ExpiryAction.Escalate,
            priority: NotificationPriority.Urgent, payload: "{\"capability\":\"calendar.delete\",\"n\":[1,2]}");
        await bus.PublishAsync(original);

        var back = (await bus.GetAsync("msg_p"))!;

        Assert.Equal(original.Type, back.Type);
        Assert.Equal(original.From, back.From);
        Assert.Equal(original.To, back.To);
        Assert.Equal(original.Priority, back.Priority);
        Assert.Equal(ExpiryAction.Escalate, back.OnExpire);
        Assert.Equal(original.ExpiresAt, back.ExpiresAt);
        Assert.Equal(original.Decision!.Rationale, back.Decision!.Rationale);
        Assert.Equal(original.Payload.GetRawText(), back.Payload.GetRawText());
    }

    [Fact]
    public async Task L_audit_del_messaggio_non_contiene_i_segreti_del_payload()
    {
        // La redazione vera sta nell'audit (SecretRedactor): qui si verifica solo che il payload grande non venga scritto per intero.
        var bus = Bus();
        await bus.PublishAsync(Msgs.Make("msg_big", payload: "{\"text\":\"" + new string('x', 10_000) + "\"}"));
        var data = _audit.Events.Single(e => e.Type == AuditEventTypes.MessageSent).Data!.Value;
        Assert.False(data.TryGetProperty("payload", out _));
        Assert.True(data.GetProperty("payloadLength").GetInt32() > 10_000);
    }
}
