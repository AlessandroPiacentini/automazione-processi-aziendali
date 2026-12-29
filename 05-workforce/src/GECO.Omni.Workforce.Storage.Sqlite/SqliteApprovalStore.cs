using Microsoft.Data.Sqlite;

namespace GECO.Omni.Workforce.Storage.Sqlite;

/// <summary>
/// <see cref="IApprovalStore"/> su SQLite (FR-051, FR-052). Un'approvazione concessa vale per <b>una</b> tool call esatta
/// (agente, capability, tool, hash degli argomenti) e solo per <see cref="UsableFor"/> dopo la decisione; si consuma con un
/// aggiornamento condizionale dentro una transazione, quindi due chiamate concorrenti non la usano due volte.
/// </summary>
public sealed class SqliteApprovalStore : SqliteStore, IApprovalStore
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS approvals (
            id TEXT PRIMARY KEY,
            tenant TEXT NOT NULL,
            agent_id TEXT NOT NULL,
            capability TEXT NOT NULL,
            tool_name TEXT NOT NULL,
            arguments_hash TEXT NOT NULL,
            preview TEXT NOT NULL,
            trace_id TEXT NOT NULL,
            created_at TEXT NOT NULL,
            expires_at TEXT NOT NULL,
            status TEXT NOT NULL,
            decided_by TEXT NULL,
            note TEXT NULL,
            usable_until TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_approvals_lookup ON approvals (tenant, agent_id, capability, tool_name, arguments_hash, status);
        """;

    private const string Columns = "id, tenant, agent_id, capability, tool_name, arguments_hash, preview, trace_id, created_at, expires_at, status, decided_by, note, usable_until";

    /// <summary>Apre il database; <paramref name="usableFor"/> è per quanto un'approvazione concessa resta consumabile (default 30 minuti).</summary>
    public SqliteApprovalStore(string databaseFile, TimeSpan? usableFor = null) : base(databaseFile, Schema) =>
        UsableFor = usableFor ?? TimeSpan.FromMinutes(30);

    /// <summary>Per quanto un'approvazione concessa resta consumabile.</summary>
    public TimeSpan UsableFor { get; }

    /// <inheritdoc />
    public async ValueTask CreateAsync(ApprovalRecord request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Status != ApprovalStatus.Pending)
            throw new ArgumentException("Una richiesta nasce in attesa.", nameof(request));

        await WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, $"INSERT INTO approvals ({Columns}) VALUES ($id, $t, $a, $cap, $tool, $h, $p, $trace, $cr, $ex, $st, NULL, NULL, NULL);",
                ("$id", request.Id), ("$t", request.Agent.TenantId), ("$a", request.Agent.AgentId), ("$cap", request.Capability), ("$tool", request.ToolName),
                ("$h", request.ArgumentsHash), ("$p", request.Preview), ("$trace", request.TraceId), ("$cr", Stamp(request.CreatedAt)),
                ("$ex", Stamp(request.ExpiresAt)), ("$st", nameof(ApprovalStatus.Pending)));
            return cmd.ExecuteNonQuery();
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<ApprovalRecord?> GetAsync(string approvalId, CancellationToken ct = default) =>
        WithConnectionAsync(c => Read(c, null, approvalId), ct);

    /// <inheritdoc />
    public ValueTask<bool> DecideAsync(string approvalId, ApprovalStatus status, string decidedBy, string? note, DateTimeOffset at, CancellationToken ct = default)
    {
        if (status is ApprovalStatus.Pending or ApprovalStatus.Consumed or ApprovalStatus.Expired)
            throw new ArgumentException("Il CEO decide approva, modifica o rifiuta.", nameof(status));
        ArgumentException.ThrowIfNullOrWhiteSpace(decidedBy);

        return InTransactionAsync((c, tx) =>
        {
            var current = Read(c, tx, approvalId);
            if (current is null || current.Status != ApprovalStatus.Pending)
                return false;

            // Una richiesta scaduta non si approva più: il pulsante premuto in ritardo non sblocca nulla.
            if (current.ExpiresAt <= at)
            {
                using var expire = Command(c, tx, "UPDATE approvals SET status = $s WHERE id = $id AND status = 'Pending';", ("$s", nameof(ApprovalStatus.Expired)), ("$id", approvalId));
                expire.ExecuteNonQuery();
                return false;
            }

            var usableUntil = status == ApprovalStatus.Approved ? Stamp(at + UsableFor) : null;
            using var cmd = Command(c, tx, "UPDATE approvals SET status = $s, decided_by = $by, note = $n, usable_until = $u WHERE id = $id AND status = 'Pending';",
                ("$s", status.ToString()), ("$by", decidedBy), ("$n", note), ("$u", usableUntil), ("$id", approvalId));
            return cmd.ExecuteNonQuery() == 1;
        }, ct);
    }

    /// <inheritdoc />
    public ValueTask<bool> MarkExpiredAsync(string approvalId, DateTimeOffset at, CancellationToken ct = default) =>
        WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "UPDATE approvals SET status = $s WHERE id = $id AND status IN ('Pending', 'Approved');", ("$s", nameof(ApprovalStatus.Expired)), ("$id", approvalId));
            return cmd.ExecuteNonQuery() == 1;
        }, ct);

    /// <inheritdoc />
    public ValueTask<ApprovalRecord?> TryConsumeAsync(AgentIdentity agent, string capability, string toolName, string argumentsHash, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(agent);
        return InTransactionAsync((c, tx) =>
        {
            string? id;
            using (var find = Command(c, tx, """
                SELECT id FROM approvals
                WHERE tenant = $t AND agent_id = $a AND capability = $cap AND tool_name = $tool AND arguments_hash = $h
                  AND status = 'Approved' AND usable_until >= $now
                ORDER BY created_at LIMIT 1;
                """, ("$t", agent.TenantId), ("$a", agent.AgentId), ("$cap", capability), ("$tool", toolName), ("$h", argumentsHash), ("$now", Stamp(now))))
            {
                id = find.ExecuteScalar() as string;
            }
            if (id is null)
                return null;

            using var consume = Command(c, tx, "UPDATE approvals SET status = 'Consumed' WHERE id = $id AND status = 'Approved';", ("$id", id));
            return consume.ExecuteNonQuery() == 1 ? Read(c, tx, id) : null;
        }, ct);
    }

    private static ApprovalRecord? Read(SqliteConnection c, SqliteTransaction? tx, string id)
    {
        using var cmd = Command(c, tx, $"SELECT {Columns} FROM approvals WHERE id = $id;", ("$id", id));
        using var r = cmd.ExecuteReader();
        if (!r.Read())
            return null;
        return new ApprovalRecord(
            r.GetString(0),
            new AgentIdentity(r.GetString(2), r.GetString(1)),
            r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7),
            ParseStamp(r.GetString(8)), ParseStamp(r.GetString(9)),
            Enum.Parse<ApprovalStatus>(r.GetString(10)),
            r.IsDBNull(11) ? null : r.GetString(11),
            r.IsDBNull(12) ? null : r.GetString(12),
            r.IsDBNull(13) ? null : ParseStamp(r.GetString(13)));
    }
}
