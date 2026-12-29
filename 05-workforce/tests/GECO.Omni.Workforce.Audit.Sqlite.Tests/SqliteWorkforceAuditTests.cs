using System.Text.Json;
using GECO.Omni.Workforce.Audit;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GECO.Omni.Workforce.Audit.Tests;

public sealed class SqliteWorkforceAuditTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wf-audit-" + Guid.NewGuid().ToString("N"));
    private readonly SqliteWorkforceAudit _audit;

    public SqliteWorkforceAuditTests() => _audit = new SqliteWorkforceAudit(_root);

    public void Dispose()
    {
        _audit.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { /* file ancora in uso: pulizia best effort */ }
    }

    private static WorkforceAuditEvent Event(string tenant = "personale", string type = AuditEventTypes.ToolBlocked, string? trace = "trc_1", JsonElement? data = null, DecisionRecord? decision = null, TokenUsage? usage = null) =>
        new(tenant, "agent:ops.calendario", type, "tool", "Read", trace, "spn_1", data, decision, usage, "denied");

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private string DbPath(string tenant) => Path.Combine(_root, tenant, "audit.db");

    private void Sql(string tenant, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DbPath(tenant), Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public async Task Una_catena_nuova_o_di_un_tenant_senza_eventi_verifica()
    {
        var empty = await _audit.VerifyAsync("personale");
        Assert.True(empty.Intact);
        Assert.Equal(0, empty.Events);

        await _audit.AppendAsync(Event());
        var result = await _audit.VerifyAsync("personale");
        Assert.True(result.Intact);
        Assert.Equal(1, result.Events);
    }

    [Fact]
    public async Task L_evento_si_rilegge_per_trace_con_tutti_i_campi()
    {
        var decision = new DecisionRecord("Il tool non è nei permessi", ["chiedere approvazione"], ["msg_1"], 0.9);
        var usage = new TokenUsage(10, 20, 30, 40);
        var id = await _audit.AppendAsync(Event(data: Json("""{"reason":"default deny","n":3}"""), decision: decision, usage: usage));
        await _audit.AppendAsync(Event(trace: "trc_altra"));

        var trace = await _audit.GetTraceAsync("personale", "trc_1");

        var recorded = Assert.Single(trace);
        Assert.Equal(id, recorded.EventId);
        Assert.Equal(AuditEventTypes.ToolBlocked, recorded.Event.Type);
        Assert.Equal("agent:ops.calendario", recorded.Event.Actor);
        Assert.Equal("tool", recorded.Event.SubjectKind);
        Assert.Equal("Read", recorded.Event.SubjectId);
        Assert.Equal("spn_1", recorded.Event.SpanId);
        Assert.Equal("denied", recorded.Event.Outcome);
        Assert.Equal(usage, recorded.Event.Usage);
        Assert.Equal(decision.Rationale, recorded.Event.Decision!.Rationale);
        Assert.Equal(["chiedere approvazione"], recorded.Event.Decision.DiscardedAlternatives);
        Assert.Equal(0.9, recorded.Event.Decision.Confidence);
        Assert.Equal(3, recorded.Event.Data!.Value.GetProperty("n").GetInt32());
    }

    [Fact]
    public async Task I_segreti_non_arrivano_su_disco()
    {
        await _audit.AppendAsync(Event(
            data: Json("""{"args":{"password":"hunter2hunter2","testo":"api_key=sk-ant-abcdefghijklmnop"}}"""),
            decision: new DecisionRecord("Uso il token ghp_0123456789abcdefghijABCDEFGHIJ", [], [])));
        _audit.Dispose();
        SqliteConnection.ClearAllPools();

        var bytes = await File.ReadAllBytesAsync(DbPath("personale"));
        var text = System.Text.Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain("hunter2", text, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-ant-abcdefghijklmnop", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ghp_0123456789", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_dettaglio_alterato_rompe_la_verifica()
    {
        var id = await _audit.AppendAsync(Event(data: Json("""{"x":1}""")));
        Sql("personale", $"UPDATE audit_details SET detail_json = '{{\"x\":2}}' WHERE event_id = '{id}';");

        var result = await _audit.VerifyAsync("personale");

        Assert.False(result.Intact);
        Assert.Contains("alterato", result.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_dettaglio_cancellato_rompe_la_verifica()
    {
        var id = await _audit.AppendAsync(Event());
        Sql("personale", $"DELETE FROM audit_details WHERE event_id = '{id}';");

        var result = await _audit.VerifyAsync("personale");

        Assert.False(result.Intact);
        Assert.Contains("mancante", result.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_evento_di_catena_alterato_rompe_la_verifica()
    {
        await _audit.AppendAsync(Event());
        await _audit.AppendAsync(Event(type: AuditEventTypes.ToolAllowed));
        Sql("personale", "UPDATE audit_events SET outcome = 'ok' WHERE seq = 1;");

        var result = await _audit.VerifyAsync("personale");

        Assert.False(result.Intact);
        Assert.Contains("catena", result.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_evento_cancellato_dalla_catena_rompe_la_verifica()
    {
        await _audit.AppendAsync(Event());
        await _audit.AppendAsync(Event());
        await _audit.AppendAsync(Event());
        Sql("personale", "DELETE FROM audit_events WHERE seq = 2;");

        Assert.False((await _audit.VerifyAsync("personale")).Intact);
    }

    [Fact]
    public async Task I_tenant_hanno_file_e_catene_separate()
    {
        await _audit.AppendAsync(Event("personale", trace: "trc_comune"));
        await _audit.AppendAsync(Event("cliente-beta", trace: "trc_comune"));
        await _audit.AppendAsync(Event("cliente-beta", trace: "trc_comune"));

        Assert.True(File.Exists(DbPath("personale")));
        Assert.True(File.Exists(DbPath("cliente-beta")));
        Assert.Single(await _audit.GetTraceAsync("personale", "trc_comune"));
        Assert.Equal(2, (await _audit.GetTraceAsync("cliente-beta", "trc_comune")).Count);

        Sql("cliente-beta", "UPDATE audit_events SET actor = 'x' WHERE seq = 1;");
        Assert.True((await _audit.VerifyAsync("personale")).Intact);
        Assert.False((await _audit.VerifyAsync("cliente-beta")).Intact);
    }

    [Theory]
    [InlineData("../altro")]
    [InlineData("Personale")]
    [InlineData("a/b")]
    [InlineData("")]
    public async Task Un_tenant_malformato_e_rifiutato_senza_toccare_il_disco(string tenant)
    {
        await Assert.ThrowsAsync<ArgumentException>(async () => await _audit.AppendAsync(Event(tenant)));
        await Assert.ThrowsAsync<ArgumentException>(async () => await _audit.VerifyAsync(tenant));
        Assert.False(Directory.Exists(_root) && Directory.GetDirectories(_root).Length > 0);
    }

    [Fact]
    public async Task Un_campo_con_il_separatore_della_catena_e_rifiutato()
    {
        var bad = Event() with { Actor = "agent:x|y" };
        await Assert.ThrowsAsync<ArgumentException>(async () => await _audit.AppendAsync(bad));
    }

    [Fact]
    public async Task Gli_eventi_recenti_sono_dal_piu_nuovo()
    {
        await _audit.AppendAsync(Event(type: AuditEventTypes.ToolCalled));
        await _audit.AppendAsync(Event(type: AuditEventTypes.ToolBlocked));
        await _audit.AppendAsync(Event(type: AuditEventTypes.ToolAllowed));

        var recent = await _audit.GetRecentAsync("personale", 2);

        Assert.Equal([AuditEventTypes.ToolAllowed, AuditEventTypes.ToolBlocked], recent.Select(r => r.Event.Type));
    }

    [Fact]
    public async Task Gli_append_concorrenti_non_rompono_la_catena()
    {
        await Task.WhenAll(Enumerable.Range(0, 40).Select(i =>
            Task.Run(async () => await _audit.AppendAsync(Event(trace: "trc_" + (i % 4))))));

        var result = await _audit.VerifyAsync("personale");

        Assert.True(result.Intact, result.Problem);
        Assert.Equal(40, result.Events);
    }

    [Fact]
    public async Task La_catena_sopravvive_alla_riapertura_e_continua()
    {
        await _audit.AppendAsync(Event());
        _audit.Dispose();

        using var reopened = new SqliteWorkforceAudit(_root);
        await reopened.AppendAsync(Event());

        var result = await reopened.VerifyAsync("personale");
        Assert.True(result.Intact);
        Assert.Equal(2, result.Events);
    }
}
