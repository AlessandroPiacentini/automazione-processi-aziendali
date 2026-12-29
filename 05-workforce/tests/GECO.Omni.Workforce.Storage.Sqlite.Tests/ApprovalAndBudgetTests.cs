using GECO.Omni.Workforce;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GECO.Omni.Workforce.Storage.Sqlite.Tests;

public sealed class ApprovalAndBudgetTests : IDisposable
{
    private static readonly DateTimeOffset T0 = Msgs.T0;
    private static readonly AgentIdentity Cal = new("ops.calendario", "personale");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-state-" + Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _open = [];

    public void Dispose()
    {
        foreach (var d in _open) d.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    private SqliteApprovalStore Approvals(TimeSpan? usableFor = null)
    {
        var s = new SqliteApprovalStore(Path.Combine(_dir, "approvals.db"), usableFor);
        _open.Add(s);
        return s;
    }

    private SqliteBudgetLedger Budget(TimeZoneInfo? zone = null)
    {
        var s = new SqliteBudgetLedger(Path.Combine(_dir, "budget.db"), zone);
        _open.Add(s);
        return s;
    }

    private static ApprovalRecord Request(string id = "thr_1", AgentIdentity? agent = null, string hash = "H1", string tool = "mcp__cal__move_event", string capability = "calendar.move_with_guests") =>
        new(id, agent ?? Cal, capability, tool, hash, "Sposta la call", "trc_1", T0, T0.AddHours(1));

    [Fact]
    public async Task Una_richiesta_nasce_in_attesa_e_si_rilegge()
    {
        var store = Approvals();
        await store.CreateAsync(Request());
        var back = (await store.GetAsync("thr_1"))!;
        Assert.Equal(ApprovalStatus.Pending, back.Status);
        Assert.Equal(Cal, back.Agent);
        Assert.Equal("H1", back.ArgumentsHash);
        Assert.Equal(T0.AddHours(1), back.ExpiresAt);
        Assert.Null(await store.GetAsync("thr_nessuna"));
    }

    [Fact]
    public async Task Un_id_duplicato_e_rifiutato()
    {
        var store = Approvals();
        await store.CreateAsync(Request());
        await Assert.ThrowsAnyAsync<Exception>(async () => await store.CreateAsync(Request()));
    }

    [Fact]
    public async Task Si_decide_una_volta_sola()
    {
        var store = Approvals();
        await store.CreateAsync(Request());

        Assert.True(await store.DecideAsync("thr_1", ApprovalStatus.Approved, "ceo", "ok", T0.AddMinutes(1)));
        Assert.False(await store.DecideAsync("thr_1", ApprovalStatus.Rejected, "ceo", null, T0.AddMinutes(2)));
        Assert.False(await store.DecideAsync("thr_inesistente", ApprovalStatus.Approved, "ceo", null, T0));
        var back = (await store.GetAsync("thr_1"))!;
        Assert.Equal(ApprovalStatus.Approved, back.Status);
        Assert.Equal("ceo", back.DecidedBy);
        Assert.Equal(T0.AddMinutes(31), back.UsableUntil);
    }

    [Theory]
    [InlineData(ApprovalStatus.Pending)]
    [InlineData(ApprovalStatus.Consumed)]
    [InlineData(ApprovalStatus.Expired)]
    public async Task Il_ceo_non_puo_decidere_uno_stato_di_sistema(ApprovalStatus status)
    {
        var store = Approvals();
        await store.CreateAsync(Request());
        await Assert.ThrowsAsync<ArgumentException>(async () => await store.DecideAsync("thr_1", status, "ceo", null, T0));
    }

    [Fact]
    public async Task Il_pulsante_premuto_dopo_la_scadenza_non_approva_e_marca_scaduta()
    {
        var store = Approvals();
        await store.CreateAsync(Request());

        Assert.False(await store.DecideAsync("thr_1", ApprovalStatus.Approved, "ceo", null, T0.AddHours(2)));

        Assert.Equal(ApprovalStatus.Expired, (await store.GetAsync("thr_1"))!.Status);
        Assert.Null(await store.TryConsumeAsync(Cal, "calendar.move_with_guests", "mcp__cal__move_event", "H1", T0.AddHours(2)));
    }

    [Fact]
    public async Task Un_approvazione_si_consuma_solo_per_la_chiamata_esatta_e_una_volta_sola()
    {
        var store = Approvals();
        await store.CreateAsync(Request());
        await store.DecideAsync("thr_1", ApprovalStatus.Approved, "ceo", null, T0);
        var now = T0.AddMinutes(5);

        Assert.Null(await store.TryConsumeAsync(Cal, "calendar.move_with_guests", "mcp__cal__move_event", "ALTRO", now));
        Assert.Null(await store.TryConsumeAsync(Cal, "calendar.delete", "mcp__cal__move_event", "H1", now));
        Assert.Null(await store.TryConsumeAsync(Cal, "calendar.move_with_guests", "mcp__cal__delete_event", "H1", now));
        Assert.Null(await store.TryConsumeAsync(new AgentIdentity("ops.dev", "personale"), "calendar.move_with_guests", "mcp__cal__move_event", "H1", now));
        Assert.Null(await store.TryConsumeAsync(new AgentIdentity("ops.calendario", "cliente-beta"), "calendar.move_with_guests", "mcp__cal__move_event", "H1", now));

        var consumed = await store.TryConsumeAsync(Cal, "calendar.move_with_guests", "mcp__cal__move_event", "H1", now);
        Assert.Equal("thr_1", consumed!.Id);
        Assert.Null(await store.TryConsumeAsync(Cal, "calendar.move_with_guests", "mcp__cal__move_event", "H1", now));
        Assert.Equal(ApprovalStatus.Consumed, (await store.GetAsync("thr_1"))!.Status);
    }

    [Fact]
    public async Task Modifica_e_rifiuto_non_sono_approvazioni()
    {
        var store = Approvals();
        await store.CreateAsync(Request("thr_m"));
        await store.CreateAsync(Request("thr_r"));
        await store.DecideAsync("thr_m", ApprovalStatus.Modified, "ceo", "meglio alle 16", T0);
        await store.DecideAsync("thr_r", ApprovalStatus.Rejected, "ceo", null, T0);

        Assert.Null(await store.TryConsumeAsync(Cal, "calendar.move_with_guests", "mcp__cal__move_event", "H1", T0.AddMinutes(1)));
        Assert.Equal("meglio alle 16", (await store.GetAsync("thr_m"))!.Note);
    }

    [Fact]
    public async Task L_approvazione_scade_dopo_la_finestra_d_uso()
    {
        var store = Approvals(TimeSpan.FromMinutes(10));
        await store.CreateAsync(Request());
        await store.DecideAsync("thr_1", ApprovalStatus.Approved, "ceo", null, T0);

        Assert.Null(await store.TryConsumeAsync(Cal, "calendar.move_with_guests", "mcp__cal__move_event", "H1", T0.AddMinutes(11)));
        Assert.NotNull(await store.TryConsumeAsync(Cal, "calendar.move_with_guests", "mcp__cal__move_event", "H1", T0.AddMinutes(10)));
    }

    [Fact]
    public async Task Cinquanta_consumi_concorrenti_della_stessa_approvazione_ne_vedono_vincere_uno()
    {
        var store = Approvals();
        await store.CreateAsync(Request());
        await store.DecideAsync("thr_1", ApprovalStatus.Approved, "ceo", null, T0);

        var results = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(async () =>
            await store.TryConsumeAsync(Cal, "calendar.move_with_guests", "mcp__cal__move_event", "H1", T0.AddMinutes(1)))));

        Assert.Equal(1, results.Count(r => r is not null));
    }

    [Fact]
    public async Task Marcare_scaduta_vale_per_una_richiesta_in_attesa_o_approvata_e_non_usata()
    {
        var store = Approvals();
        await store.CreateAsync(Request("thr_a"));
        await store.CreateAsync(Request("thr_b"));
        await store.DecideAsync("thr_b", ApprovalStatus.Approved, "ceo", null, T0);

        Assert.True(await store.MarkExpiredAsync("thr_a", T0));
        Assert.False(await store.MarkExpiredAsync("thr_a", T0));
        // approvata ma non usata mentre la richiesta scadeva: scade anch'essa, non resta un via libera per 30 minuti
        Assert.True(await store.MarkExpiredAsync("thr_b", T0));
        Assert.Equal(ApprovalStatus.Expired, (await store.GetAsync("thr_b"))!.Status);
        Assert.Null(await store.TryConsumeAsync(Cal, "calendar.move_with_guests", "mcp__cal__move_event", "H1", T0.AddMinutes(1)));
    }

    [Fact]
    public async Task Le_approvazioni_sopravvivono_al_riavvio()
    {
        var first = Approvals();
        await first.CreateAsync(Request());
        await first.DecideAsync("thr_1", ApprovalStatus.Approved, "ceo", null, T0);
        first.Dispose();

        var second = Approvals();
        Assert.NotNull(await second.TryConsumeAsync(Cal, "calendar.move_with_guests", "mcp__cal__move_event", "H1", T0.AddMinutes(1)));
    }

    [Fact]
    public async Task Il_budget_somma_per_agente_e_per_giorno_e_tiene_a_parte_la_cache()
    {
        var ledger = Budget();
        await ledger.RecordAsync(Cal, new TokenUsage(100, 50, 1000, 20), T0);
        await ledger.RecordAsync(Cal, new TokenUsage(10, 5, 500, 0), T0.AddHours(3));

        var usage = await ledger.GetDailyAsync(Cal, T0);
        Assert.Equal(185, usage.Tokens);          // 100+50+20 + 10+5
        Assert.Equal(1500, usage.CacheReadTokens);
        Assert.Equal(BudgetUsage.Zero, await ledger.GetDailyAsync(Cal, T0.AddDays(1)));
        Assert.Equal(BudgetUsage.Zero, await ledger.GetDailyAsync(new AgentIdentity("ops.dev", "personale"), T0));
        Assert.Equal(BudgetUsage.Zero, await ledger.GetDailyAsync(new AgentIdentity("ops.calendario", "cliente-beta"), T0));
    }

    [Fact]
    public async Task Il_giorno_segue_il_fuso_indicato()
    {
        var zurich = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
        var ledger = Budget(zurich);
        var lateEvening = new DateTimeOffset(2026, 11, 17, 23, 30, 0, TimeSpan.Zero); // 00:30 del 18 a Zurigo
        await ledger.RecordAsync(Cal, new TokenUsage(100, 0, 0, 0), lateEvening);

        Assert.Equal(100, (await ledger.GetDailyAsync(Cal, new DateTimeOffset(2026, 11, 18, 8, 0, 0, TimeSpan.Zero))).Tokens);
        Assert.Equal(0, (await ledger.GetDailyAsync(Cal, new DateTimeOffset(2026, 11, 17, 12, 0, 0, TimeSpan.Zero))).Tokens);
    }

    [Fact]
    public async Task Token_negativi_sono_rifiutati_e_i_totali_sopravvivono_al_riavvio()
    {
        var ledger = Budget();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await ledger.RecordAsync(Cal, new TokenUsage(-1, 0, 0, 0), T0));
        await ledger.RecordAsync(Cal, new TokenUsage(7, 3, 0, 0), T0);
        ledger.Dispose();

        Assert.Equal(10, (await Budget().GetDailyAsync(Cal, T0)).Tokens);
    }

    [Fact]
    public async Task Scritture_concorrenti_di_budget_non_perdono_token()
    {
        var ledger = Budget();
        await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => Task.Run(async () =>
            await ledger.RecordAsync(Cal, new TokenUsage(1, 1, 0, 0), T0))));
        Assert.Equal(200, (await ledger.GetDailyAsync(Cal, T0)).Tokens);
    }

    [Fact]
    public async Task Il_thread_ha_una_sessione_stabile_che_diventa_riprendibile_dopo_l_avvio_e_sopravvive_al_riavvio()
    {
        var dbFile = Path.Combine(_dir, "threads.db");
        var store = new SqliteThreadSessions(dbFile);
        _open.Add(store);

        var first = await store.GetOrCreateAsync(Cal, "thr_1", "msg_task");
        Assert.False(first.Started);
        Assert.Equal("msg_task", first.TaskMessageId);
        Assert.Equal(first.SessionId, (await store.GetOrCreateAsync(Cal, "thr_1")).SessionId);
        Assert.NotEqual(first.SessionId, (await store.GetOrCreateAsync(Cal, "thr_2")).SessionId);
        Assert.NotEqual(first.SessionId, (await store.GetOrCreateAsync(new AgentIdentity("ops.dev", "personale"), "thr_1")).SessionId);
        Assert.NotEqual(first.SessionId, (await store.GetOrCreateAsync(new AgentIdentity("ops.calendario", "cliente-beta"), "thr_1")).SessionId);

        await store.MarkStartedAsync(Cal, "thr_1");
        store.Dispose();

        var reopened = new SqliteThreadSessions(dbFile);
        _open.Add(reopened);
        var again = await reopened.GetOrCreateAsync(Cal, "thr_1");
        Assert.Equal(first.SessionId, again.SessionId);
        Assert.True(again.Started);
        Assert.Equal("msg_task", again.TaskMessageId);

        await reopened.ForgetAsync(Cal, "thr_1");
        var fresh = await reopened.GetOrCreateAsync(Cal, "thr_1");
        Assert.NotEqual(first.SessionId, fresh.SessionId);
        Assert.False(fresh.Started);
    }
}
