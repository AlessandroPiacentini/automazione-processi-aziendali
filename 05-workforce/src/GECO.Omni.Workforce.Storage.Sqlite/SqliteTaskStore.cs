using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace GECO.Omni.Workforce.Storage.Sqlite;

/// <summary><see cref="ITaskStore"/> su SQLite: la coda dello Scheduler sopravvive al riavvio del control plane (doc 06 §6).</summary>
public sealed class SqliteTaskStore : SqliteStore, ITaskStore
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS scheduled_tasks (
            id TEXT PRIMARY KEY,
            tenant TEXT NOT NULL,
            agent_id TEXT NOT NULL,
            requirements TEXT NOT NULL,
            preferred_nodes TEXT NOT NULL,
            on_offline TEXT NOT NULL,
            is_long INTEGER NOT NULL,
            urgent INTEGER NOT NULL,
            state INTEGER NOT NULL,
            node_id TEXT NULL,
            attempts INTEGER NOT NULL,
            wake_attempts INTEGER NOT NULL,
            checkpoint TEXT NULL,
            enqueued_at TEXT NOT NULL,
            sla_deadline TEXT NOT NULL,
            escalated_at TEXT NULL,
            wake_requested_at TEXT NULL,
            updated_at TEXT NOT NULL,
            note TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_scheduled_tasks_state ON scheduled_tasks (state, enqueued_at);
        """;

    /// <summary>Apre il database.</summary>
    public SqliteTaskStore(string databaseFile) : base(databaseFile, Schema)
    {
    }

    /// <inheritdoc />
    public async ValueTask<bool> AddAsync(ScheduledTask task, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        return await WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, """
                INSERT OR IGNORE INTO scheduled_tasks (id, tenant, agent_id, requirements, preferred_nodes, on_offline, is_long, urgent, state, node_id, attempts, wake_attempts,
                    checkpoint, enqueued_at, sla_deadline, escalated_at, wake_requested_at, updated_at, note)
                VALUES ($id, $tenant, $agent, $req, $pref, $off, $long, $urgent, $state, $node, $att, $wake, $cp, $enq, $sla, $esc, $wreq, $upd, $note);
                """, Parameters(task));
            return cmd.ExecuteNonQuery() == 1;
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> UpdateAsync(ScheduledTask task, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        return await WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, """
                UPDATE scheduled_tasks SET tenant = $tenant, agent_id = $agent, requirements = $req, preferred_nodes = $pref, on_offline = $off, is_long = $long, urgent = $urgent,
                    state = $state, node_id = $node, attempts = $att, wake_attempts = $wake, checkpoint = $cp, enqueued_at = $enq, sla_deadline = $sla, escalated_at = $esc,
                    wake_requested_at = $wreq, updated_at = $upd, note = $note
                WHERE id = $id;
                """, Parameters(task));
            return cmd.ExecuteNonQuery() == 1;
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<ScheduledTask?> GetAsync(string id, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return await WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, Select + " WHERE id = $id;", ("$id", id));
            using var r = cmd.ExecuteReader();
            return r.Read() ? Read(r) : null;
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<ScheduledTask>> ListAsync(IReadOnlyCollection<ScheduledTaskState> states, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(states);
        if (states.Count == 0)
            return [];
        return await WithConnectionAsync<IReadOnlyList<ScheduledTask>>(c =>
        {
            using var cmd = Command(c, null, Select + $" WHERE state IN ({string.Join(",", states.Select(s => (int)s))}) ORDER BY enqueued_at, id;");
            using var r = cmd.ExecuteReader();
            var list = new List<ScheduledTask>();
            while (r.Read())
                list.Add(Read(r));
            return list;
        }, ct).ConfigureAwait(false);
    }

    private const string Select = """
        SELECT id, tenant, agent_id, requirements, preferred_nodes, on_offline, is_long, urgent, state, node_id, attempts, wake_attempts, checkpoint,
               enqueued_at, sla_deadline, escalated_at, wake_requested_at, updated_at, note FROM scheduled_tasks
        """;

    private static (string, object?)[] Parameters(ScheduledTask t) =>
    [
        ("$id", t.Id), ("$tenant", t.Tenant), ("$agent", t.AgentId),
        ("$req", JsonSerializer.Serialize(t.Requirements)), ("$pref", JsonSerializer.Serialize(t.PreferredNodes)),
        ("$off", t.OnOffline), ("$long", t.Long ? 1 : 0), ("$urgent", t.Urgent ? 1 : 0), ("$state", (int)t.State), ("$node", t.NodeId),
        ("$att", t.Attempts), ("$wake", t.WakeAttempts), ("$cp", t.Checkpoint),
        ("$enq", Iso(t.EnqueuedAt)), ("$sla", Iso(t.SlaDeadline)), ("$esc", t.EscalatedAt is { } e ? Iso(e) : null),
        ("$wreq", t.WakeRequestedAt is { } w ? Iso(w) : null), ("$upd", Iso(t.UpdatedAt)), ("$note", t.Note),
    ];

    private static ScheduledTask Read(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2),
        JsonSerializer.Deserialize<List<string>>(r.GetString(3)) ?? [], JsonSerializer.Deserialize<List<string>>(r.GetString(4)) ?? [],
        r.GetString(5), r.GetInt32(6) == 1, r.GetInt32(7) == 1, (ScheduledTaskState)r.GetInt32(8),
        r.IsDBNull(9) ? null : r.GetString(9), r.GetInt32(10), r.GetInt32(11), r.IsDBNull(12) ? null : r.GetString(12),
        Parse(r.GetString(13)), Parse(r.GetString(14)), r.IsDBNull(15) ? null : Parse(r.GetString(15)), r.IsDBNull(16) ? null : Parse(r.GetString(16)),
        Parse(r.GetString(17)), r.IsDBNull(18) ? null : r.GetString(18));

    private static string Iso(DateTimeOffset t) => t.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset Parse(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
