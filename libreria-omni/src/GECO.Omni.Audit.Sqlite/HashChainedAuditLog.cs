using Microsoft.Data.Sqlite;

namespace GECO.Omni.Audit;

/// <summary>
/// Implementazione SQLite di <see cref="IAuditLog"/>: append-only, ogni riga concatena l'hash SHA-256
/// della precedente (<see cref="AuditEvent.PrevHash"/>). La <b>logica di hash è condivisa</b>
/// (<see cref="AuditHashChain"/>), così la catena è identica a quella delle altre implementazioni e
/// quindi migrabile. Una singola connessione persistente per l'intera vita dell'istanza (richiesto per
/// <c>Data Source=:memory:</c>, che altrimenti sparirebbe alla chiusura della connessione).
///
/// <para><b>Un solo lock per TUTTO l'accesso alla connessione</b> (non solo gli append): un
/// <see cref="SqliteConnection"/> non è documentato come sicuro per l'uso concorrente da più thread,
/// nemmeno fra un writer e un reader.</para>
/// </summary>
public sealed class HashChainedAuditLog : IAuditLog, IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);

    private readonly TimeProvider _time;

    /// <summary>Apre (creando se necessario) il database SQLite indicato in <paramref name="options"/>. <paramref name="time"/>: l'orologio dei timestamp (default: quello di sistema).</summary>
    public HashChainedAuditLog(AuditOptions options, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _time = time ?? TimeProvider.System;
        _connection = new SqliteConnection(options.ConnectionString);
        _connection.Open();
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS audit_events (
                seq INTEGER PRIMARY KEY AUTOINCREMENT,
                id TEXT NOT NULL,
                timestamp TEXT NOT NULL,
                actor TEXT NOT NULL,
                action TEXT NOT NULL,
                target TEXT NOT NULL,
                input_hash TEXT NULL,
                outcome TEXT NOT NULL,
                state_before_hash TEXT NULL,
                state_after_hash TEXT NULL,
                prev_hash TEXT NOT NULL,
                hash TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public async Task<AuditEvent> AppendAsync(AuditEventDraft draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        await _connectionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var prevHash = await GetLastHashAsync(ct).ConfigureAwait(false) ?? AuditHashChain.GenesisHash;
            var id = Guid.NewGuid().ToString("N");
            var timestamp = _time.GetUtcNow().UtcDateTime;
            var hash = AuditHashChain.Compute(prevHash, id, timestamp, draft.Actor, draft.Action, draft.Target,
                draft.InputHash, draft.Outcome, draft.StateBeforeHash, draft.StateAfterHash);

            var ev = new AuditEvent(id, timestamp, draft.Actor, draft.Action, draft.Target,
                draft.InputHash, draft.Outcome, draft.StateBeforeHash, draft.StateAfterHash, prevHash, hash);
            await InsertLocked(ev, ct).ConfigureAwait(false);
            return ev;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuditEvent>> GetAllAsync(CancellationToken ct = default)
    {
        await _connectionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await GetAllAsyncCore(ct).ConfigureAwait(false);
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuditEvent>> QueryAsync(AuditQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        await _connectionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var events = new List<AuditEvent>();
            using var cmd = _connection.CreateCommand();
            var where = new List<string>();
            if (!string.IsNullOrEmpty(query.Target)) { where.Add("target = $target"); cmd.Parameters.AddWithValue("$target", query.Target); }
            if (!string.IsNullOrEmpty(query.Action)) { where.Add("action = $action"); cmd.Parameters.AddWithValue("$action", query.Action); }

            var sql = "SELECT id, timestamp, actor, action, target, input_hash, outcome, state_before_hash, state_after_hash, prev_hash, hash FROM audit_events";
            if (where.Count > 0) sql += " WHERE " + string.Join(" AND ", where);
            sql += " ORDER BY seq ASC";
            if (query.Take > 0) { sql += " LIMIT $take OFFSET $skip"; cmd.Parameters.AddWithValue("$take", query.Take); cmd.Parameters.AddWithValue("$skip", Math.Max(0, query.Skip)); }
            else if (query.Skip > 0) { sql += " LIMIT -1 OFFSET $skip"; cmd.Parameters.AddWithValue("$skip", query.Skip); }
            cmd.CommandText = sql;

            using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
                events.Add(ReadEvent(reader));
            return events;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    private async Task<IReadOnlyList<AuditEvent>> GetAllAsyncCore(CancellationToken ct)
    {
        var events = new List<AuditEvent>();
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, timestamp, actor, action, target, input_hash, outcome, state_before_hash, state_after_hash, prev_hash, hash
            FROM audit_events ORDER BY seq ASC;
            """;
        using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
            events.Add(ReadEvent(reader));

        return events;
    }

    /// <inheritdoc />
    public async Task<bool> VerifyIntegrityAsync(CancellationToken ct = default)
    {
        IReadOnlyList<AuditEvent> events;
        await _connectionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            events = await GetAllAsyncCore(ct).ConfigureAwait(false);
        }
        finally
        {
            _connectionLock.Release();
        }

        var expectedPrevHash = AuditHashChain.GenesisHash;

        foreach (var e in events)
        {
            if (e.PrevHash != expectedPrevHash)
                return false;
            if (AuditHashChain.Compute(e) != e.Hash)
                return false;
            expectedPrevHash = e.Hash;
        }

        return true;
    }

    /// <summary>
    /// Inserisce un evento <b>così com'è</b> (hash inclusi), sotto il lock della connessione. Usato
    /// dall'append e — preservando la catena originale — dall'import di una migrazione.
    /// </summary>
    internal async Task ImportVerbatimAsync(AuditEvent ev, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ev);
        await _connectionLock.WaitAsync(ct).ConfigureAwait(false);
        try { await InsertLocked(ev, ct).ConfigureAwait(false); }
        finally { _connectionLock.Release(); }
    }

    private async Task InsertLocked(AuditEvent ev, CancellationToken ct)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO audit_events
                (id, timestamp, actor, action, target, input_hash, outcome, state_before_hash, state_after_hash, prev_hash, hash)
            VALUES
                ($id, $timestamp, $actor, $action, $target, $inputHash, $outcome, $stateBeforeHash, $stateAfterHash, $prevHash, $hash);
            """;
        cmd.Parameters.AddWithValue("$id", ev.Id);
        cmd.Parameters.AddWithValue("$timestamp", ev.Timestamp.ToString("O"));
        cmd.Parameters.AddWithValue("$actor", ev.Actor);
        cmd.Parameters.AddWithValue("$action", ev.Action);
        cmd.Parameters.AddWithValue("$target", ev.Target);
        cmd.Parameters.AddWithValue("$inputHash", (object?)ev.InputHash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$outcome", ev.Outcome);
        cmd.Parameters.AddWithValue("$stateBeforeHash", (object?)ev.StateBeforeHash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$stateAfterHash", (object?)ev.StateAfterHash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$prevHash", ev.PrevHash);
        cmd.Parameters.AddWithValue("$hash", ev.Hash);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private async Task<string?> GetLastHashAsync(CancellationToken ct)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT hash FROM audit_events ORDER BY seq DESC LIMIT 1;";
        var result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return result as string;
    }

    private static AuditEvent ReadEvent(SqliteDataReader reader) => new(
        Id: reader.GetString(0),
        Timestamp: DateTime.Parse(reader.GetString(1), null, System.Globalization.DateTimeStyles.RoundtripKind),
        Actor: reader.GetString(2),
        Action: reader.GetString(3),
        Target: reader.GetString(4),
        InputHash: reader.IsDBNull(5) ? null : reader.GetString(5),
        Outcome: reader.GetString(6),
        StateBeforeHash: reader.IsDBNull(7) ? null : reader.GetString(7),
        StateAfterHash: reader.IsDBNull(8) ? null : reader.GetString(8),
        PrevHash: reader.GetString(9),
        Hash: reader.GetString(10));

    /// <summary>Chiude la connessione SQLite sottostante.</summary>
    public void Dispose()
    {
        _connection.Dispose();
        // Microsoft.Data.Sqlite mantiene l'handle nativo in un pool anche dopo Dispose():
        // senza ClearPool il file resta bloccato (es. per un successivo File.Delete del chiamante).
        SqliteConnection.ClearPool(_connection);
        _connectionLock.Dispose();
    }
}
