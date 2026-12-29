using System.Text.Json;
using System.Text.Json.Serialization;

namespace GECO.Omni.Workforce.Storage.Sqlite;

/// <summary>I work item e le loro prove su SQLite: ogni riga porta il tenant, e ogni lettura lo filtra (nessun dato attraversa i reparti).</summary>
public sealed class SqliteWorkItemStore : SqliteStore, IWorkItemStore
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS work_items (id TEXT NOT NULL, tenant TEXT NOT NULL, created_at TEXT NOT NULL, json TEXT NOT NULL, PRIMARY KEY (tenant, id));
        CREATE TABLE IF NOT EXISTS verifications (id TEXT PRIMARY KEY, tenant TEXT NOT NULL, work_item TEXT, repository TEXT NOT NULL, baseline INTEGER NOT NULL, at TEXT NOT NULL, json TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_verifications ON verifications (tenant, work_item, at);
        CREATE TABLE IF NOT EXISTS verdicts (seq INTEGER PRIMARY KEY AUTOINCREMENT, tenant TEXT NOT NULL, work_item TEXT NOT NULL, json TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_verdicts ON verdicts (tenant, work_item);
        """;

    /// <summary>Apre il database.</summary>
    public SqliteWorkItemStore(string databaseFile) : base(databaseFile, Schema)
    {
    }

    /// <inheritdoc />
    public ValueTask CreateAsync(WorkItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Discard(WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "INSERT INTO work_items (id, tenant, created_at, json) VALUES ($id, $t, $c, $j);",
                ("$id", item.Id), ("$t", item.Tenant), ("$c", Stamp(item.CreatedAt)), ("$j", JsonSerializer.Serialize(item, Json)));
            return cmd.ExecuteNonQuery();
        }, ct));
    }

    /// <inheritdoc />
    public ValueTask<WorkItem?> GetAsync(string tenant, string id, CancellationToken ct = default) =>
        WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "SELECT json FROM work_items WHERE tenant = $t AND id = $id;", ("$t", tenant), ("$id", id));
            return cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<WorkItem>(json, Json) : null;
        }, ct);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<WorkItem>> ListAsync(string tenant, CancellationToken ct = default) =>
        WithConnectionAsync<IReadOnlyList<WorkItem>>(c =>
        {
            using var cmd = Command(c, null, "SELECT json FROM work_items WHERE tenant = $t ORDER BY created_at DESC, rowid DESC;", ("$t", tenant));
            using var reader = cmd.ExecuteReader();
            var list = new List<WorkItem>();
            while (reader.Read())
                list.Add(JsonSerializer.Deserialize<WorkItem>(reader.GetString(0), Json)!);
            return list;
        }, ct);

    /// <inheritdoc />
    public ValueTask UpdateAsync(WorkItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Discard(WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "UPDATE work_items SET json = $j WHERE tenant = $t AND id = $id;", ("$j", JsonSerializer.Serialize(item, Json)), ("$t", item.Tenant), ("$id", item.Id));
            return cmd.ExecuteNonQuery();
        }, ct));
    }

    /// <inheritdoc />
    public ValueTask AddVerificationAsync(VerificationRecord verification, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(verification);
        return Discard(WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "INSERT INTO verifications (id, tenant, work_item, repository, baseline, at, json) VALUES ($id, $t, $w, $r, $b, $a, $j);",
                ("$id", verification.Id), ("$t", verification.Tenant), ("$w", verification.WorkItemId), ("$r", verification.Repository), ("$b", verification.Baseline ? 1 : 0),
                ("$a", Stamp(verification.At)), ("$j", JsonSerializer.Serialize(verification, Json)));
            return cmd.ExecuteNonQuery();
        }, ct));
    }

    /// <inheritdoc />
    public ValueTask<VerificationRecord?> LatestVerificationAsync(string tenant, string workItemId, CancellationToken ct = default) =>
        WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "SELECT json FROM verifications WHERE tenant = $t AND work_item = $w ORDER BY at DESC, rowid DESC LIMIT 1;", ("$t", tenant), ("$w", workItemId));
            return cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<VerificationRecord>(json, Json) : null;
        }, ct);

    /// <inheritdoc />
    public ValueTask<VerificationRecord?> BaselineAsync(string tenant, string repository, CancellationToken ct = default) =>
        WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "SELECT json FROM verifications WHERE tenant = $t AND repository = $r AND baseline = 1 ORDER BY at DESC, rowid DESC LIMIT 1;", ("$t", tenant), ("$r", repository));
            return cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<VerificationRecord>(json, Json) : null;
        }, ct);

    /// <inheritdoc />
    public ValueTask AddVerdictAsync(string tenant, Verdict verdict, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(verdict);
        return Discard(WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "INSERT INTO verdicts (tenant, work_item, json) VALUES ($t, $w, $j);", ("$t", tenant), ("$w", verdict.WorkItemId), ("$j", JsonSerializer.Serialize(verdict, Json)));
            return cmd.ExecuteNonQuery();
        }, ct));
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<Verdict>> VerdictsAsync(string tenant, string workItemId, CancellationToken ct = default) =>
        WithConnectionAsync<IReadOnlyList<Verdict>>(c =>
        {
            using var cmd = Command(c, null, "SELECT json FROM verdicts WHERE tenant = $t AND work_item = $w ORDER BY seq ASC;", ("$t", tenant), ("$w", workItemId));
            using var reader = cmd.ExecuteReader();
            var list = new List<Verdict>();
            while (reader.Read())
                list.Add(JsonSerializer.Deserialize<Verdict>(reader.GetString(0), Json)!);
            return list;
        }, ct);

    private static async ValueTask Discard<T>(ValueTask<T> task) => await task.ConfigureAwait(false);
}
