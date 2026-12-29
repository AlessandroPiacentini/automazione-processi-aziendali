namespace GECO.Omni.Workforce.Storage.Sqlite;

/// <summary><see cref="IChannelMessageMap"/> su SQLite: il collegamento messaggio del canale → thread sopravvive ai riavvii (FR-004).</summary>
public sealed class SqliteChannelMessageMap : SqliteStore, IChannelMessageMap
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS channel_messages (
            channel_message_id TEXT PRIMARY KEY,
            kind INTEGER NOT NULL,
            correlation_id TEXT NOT NULL,
            tenant TEXT NOT NULL,
            text TEXT NULL
        );
        """;

    /// <summary>Apre il database.</summary>
    public SqliteChannelMessageMap(string databaseFile) : base(databaseFile, Schema) { }

    /// <inheritdoc />
    public async ValueTask RememberAsync(string channelMessageId, ChannelLink link, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channelMessageId);
        ArgumentNullException.ThrowIfNull(link);
        await WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "INSERT OR REPLACE INTO channel_messages (channel_message_id, kind, correlation_id, tenant, text) VALUES ($m, $k, $c, $t, $x);",
                ("$m", channelMessageId), ("$k", (int)link.Kind), ("$c", link.CorrelationId), ("$t", link.Tenant), ("$x", link.Text));
            return cmd.ExecuteNonQuery();
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<ChannelLink?> FindAsync(string channelMessageId, CancellationToken ct = default) =>
        WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "SELECT kind, correlation_id, tenant, text FROM channel_messages WHERE channel_message_id = $m;", ("$m", channelMessageId));
            using var r = cmd.ExecuteReader();
            return r.Read() ? new ChannelLink((ChannelLinkKind)r.GetInt32(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)) : null;
        }, ct);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<string>> FindByCorrelationAsync(string correlationId, CancellationToken ct = default) =>
        WithConnectionAsync<IReadOnlyList<string>>(c =>
        {
            using var cmd = Command(c, null, "SELECT channel_message_id FROM channel_messages WHERE correlation_id = $c;", ("$c", correlationId));
            using var r = cmd.ExecuteReader();
            var ids = new List<string>();
            while (r.Read())
                ids.Add(r.GetString(0));
            return ids;
        }, ct);

    /// <inheritdoc />
    public async ValueTask ForgetAsync(string channelMessageId, CancellationToken ct = default) =>
        await WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "DELETE FROM channel_messages WHERE channel_message_id = $m;", ("$m", channelMessageId));
            return cmd.ExecuteNonQuery();
        }, ct).ConfigureAwait(false);
}
