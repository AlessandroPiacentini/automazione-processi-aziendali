namespace GECO.Omni.Workforce.Storage.Sqlite;

/// <summary>
/// <see cref="IBudgetLedger"/> su SQLite (doc 10 §2): token per agente e per giorno. Il giorno è quello del fuso indicato
/// (default UTC): l'azzeramento del budget segue il giorno del CEO se si passa il suo fuso.
/// </summary>
public sealed class SqliteBudgetLedger : SqliteStore, IBudgetLedger, IBudgetHistory
{
    private readonly TimeZoneInfo _zone;

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS token_usage (
            tenant TEXT NOT NULL,
            agent_id TEXT NOT NULL,
            day TEXT NOT NULL,
            tokens INTEGER NOT NULL,
            cache_read_tokens INTEGER NOT NULL,
            PRIMARY KEY (tenant, agent_id, day)
        );
        """;

    /// <summary>Apre il database.</summary>
    /// <param name="databaseFile">File SQLite.</param>
    /// <param name="zone">Fuso che definisce il «giorno» (default UTC).</param>
    public SqliteBudgetLedger(string databaseFile, TimeZoneInfo? zone = null) : base(databaseFile, Schema) =>
        _zone = zone ?? TimeZoneInfo.Utc;

    /// <inheritdoc />
    public async ValueTask RecordAsync(AgentIdentity agent, TokenUsage usage, DateTimeOffset at, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentNullException.ThrowIfNull(usage);
        if (usage.InputTokens < 0 || usage.OutputTokens < 0 || usage.CacheReadTokens < 0 || usage.CacheCreationTokens < 0)
            throw new ArgumentOutOfRangeException(nameof(usage), "Token negativi.");

        var counted = checked(usage.InputTokens + usage.OutputTokens + usage.CacheCreationTokens);
        await WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, """
                INSERT INTO token_usage (tenant, agent_id, day, tokens, cache_read_tokens) VALUES ($t, $a, $d, $n, $r)
                ON CONFLICT (tenant, agent_id, day) DO UPDATE SET tokens = tokens + $n, cache_read_tokens = cache_read_tokens + $r;
                """, ("$t", agent.TenantId), ("$a", agent.AgentId), ("$d", Day(at)), ("$n", counted), ("$r", usage.CacheReadTokens));
            return cmd.ExecuteNonQuery();
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<BudgetUsage> GetDailyAsync(AgentIdentity agent, DateTimeOffset at, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(agent);
        return WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "SELECT tokens, cache_read_tokens FROM token_usage WHERE tenant = $t AND agent_id = $a AND day = $d;",
                ("$t", agent.TenantId), ("$a", agent.AgentId), ("$d", Day(at)));
            using var r = cmd.ExecuteReader();
            return r.Read() ? new BudgetUsage(r.GetInt64(0), r.GetInt64(1)) : BudgetUsage.Zero;
        }, ct);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<long>> GetDailyHistoryAsync(AgentIdentity agent, int days, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);
        var from = Day(now.AddDays(-days + 1));
        return WithConnectionAsync<IReadOnlyList<long>>(c =>
        {
            using var cmd = Command(c, null, "SELECT tokens FROM token_usage WHERE tenant = $t AND agent_id = $a AND day >= $from AND tokens > 0 ORDER BY day;",
                ("$t", agent.TenantId), ("$a", agent.AgentId), ("$from", from));
            using var r = cmd.ExecuteReader();
            var list = new List<long>();
            while (r.Read())
                list.Add(r.GetInt64(0));
            return list;
        }, ct);
    }

    private string Day(DateTimeOffset at) =>
        TimeZoneInfo.ConvertTime(at, _zone).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
