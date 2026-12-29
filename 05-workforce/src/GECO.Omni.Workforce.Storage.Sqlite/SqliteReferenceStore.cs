namespace GECO.Omni.Workforce.Storage.Sqlite;

/// <summary><see cref="IReferenceStore"/> su SQLite: la allowlist dei destinatari sopravvive ai riavvii e ogni lettura è filtrata per tenant.</summary>
public sealed class SqliteReferenceStore : SqliteStore, IReferenceStore
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS refs (
            id TEXT NOT NULL, tenant TEXT NOT NULL, kind TEXT NOT NULL, platform TEXT NULL, target TEXT NOT NULL, agent TEXT NOT NULL, created_at TEXT NOT NULL,
            PRIMARY KEY (tenant, id)
        );
        """;

    /// <summary>Apre il database.</summary>
    public SqliteReferenceStore(string databaseFile) : base(databaseFile, Schema)
    {
    }

    /// <inheritdoc />
    public async ValueTask AddAsync(CollectedReference reference, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reference);
        await WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "INSERT OR IGNORE INTO refs (id, tenant, kind, platform, target, agent, created_at) VALUES ($i, $t, $k, $p, $g, $a, $c);",
                ("$i", reference.Id), ("$t", reference.Tenant), ("$k", reference.Kind), ("$p", reference.Platform), ("$g", reference.Target), ("$a", reference.Agent), ("$c", Stamp(reference.CreatedAt)));
            return cmd.ExecuteNonQuery();
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<CollectedReference?> FindAsync(string tenant, string id, CancellationToken ct = default) =>
        WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "SELECT id, tenant, kind, platform, target, agent, created_at FROM refs WHERE tenant = $t AND id = $i;", ("$t", tenant), ("$i", id));
            using var r = cmd.ExecuteReader();
            return r.Read() ? new CollectedReference(r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetString(4), r.GetString(5), ParseStamp(r.GetString(6))) : null;
        }, ct);
}
