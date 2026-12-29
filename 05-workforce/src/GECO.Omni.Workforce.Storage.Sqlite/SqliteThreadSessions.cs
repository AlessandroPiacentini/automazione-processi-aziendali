namespace GECO.Omni.Workforce.Storage.Sqlite;

/// <summary><see cref="IThreadSessions"/> su SQLite: il filo di un task resta fra un turno e l'altro e dopo un riavvio.</summary>
public sealed class SqliteThreadSessions : SqliteStore, IThreadSessions
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS thread_sessions (
            tenant TEXT NOT NULL,
            agent_id TEXT NOT NULL,
            thread_id TEXT NOT NULL,
            session_id TEXT NOT NULL,
            started INTEGER NOT NULL DEFAULT 0,
            task_message_id TEXT NULL,
            PRIMARY KEY (tenant, agent_id, thread_id)
        );
        """;

    /// <summary>Apre il database.</summary>
    public SqliteThreadSessions(string databaseFile) : base(databaseFile, Schema) { }

    /// <inheritdoc />
    public ValueTask<ThreadSession> GetOrCreateAsync(AgentIdentity agent, string threadId, string? taskMessageId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        return InTransactionAsync((c, tx) =>
        {
            using (var find = Command(c, tx, "SELECT session_id, started, task_message_id FROM thread_sessions WHERE tenant = $t AND agent_id = $a AND thread_id = $th;",
                ("$t", agent.TenantId), ("$a", agent.AgentId), ("$th", threadId)))
            using (var r = find.ExecuteReader())
            {
                if (r.Read())
                    return new ThreadSession(Guid.Parse(r.GetString(0)), r.GetInt32(1) == 1, r.IsDBNull(2) ? null : r.GetString(2));
            }

            var id = Guid.NewGuid();
            using var insert = Command(c, tx, "INSERT INTO thread_sessions (tenant, agent_id, thread_id, session_id, started, task_message_id) VALUES ($t, $a, $th, $s, 0, $m);",
                ("$t", agent.TenantId), ("$a", agent.AgentId), ("$th", threadId), ("$s", id.ToString()), ("$m", taskMessageId));
            insert.ExecuteNonQuery();
            return new ThreadSession(id, false, taskMessageId);
        }, ct);
    }

    /// <inheritdoc />
    public async ValueTask MarkStartedAsync(AgentIdentity agent, string threadId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(agent);
        await WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "UPDATE thread_sessions SET started = 1 WHERE tenant = $t AND agent_id = $a AND thread_id = $th;",
                ("$t", agent.TenantId), ("$a", agent.AgentId), ("$th", threadId));
            return cmd.ExecuteNonQuery();
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask ForgetAsync(AgentIdentity agent, string threadId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(agent);
        await WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "DELETE FROM thread_sessions WHERE tenant = $t AND agent_id = $a AND thread_id = $th;",
                ("$t", agent.TenantId), ("$a", agent.AgentId), ("$th", threadId));
            return cmd.ExecuteNonQuery();
        }, ct).ConfigureAwait(false);
    }
}
