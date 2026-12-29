using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace GECO.Omni.Audit;

/// <summary>
/// Implementazione di default di <see cref="IAuditLog"/>: append-only su SQLite, ogni riga
/// concatena l'hash SHA-256 della precedente (<see cref="AuditEvent.PrevHash"/>). Una singola
/// connessione persistente per l'intera vita dell'istanza (richiesto per <c>Data Source=:memory:</c>,
/// che altrimenti sparirebbe alla chiusura della connessione).
///
/// <para><b>Un solo lock per TUTTO l'accesso alla connessione</b> (non solo gli append): un
/// <see cref="SqliteConnection"/> non è documentato come sicuro per l'uso concorrente da più thread,
/// nemmeno fra un writer e un reader. Trovato per ispezione del codice (non da un incidente osservato:
/// un'indagine su un test rosso di <c>GECO.Omni.Cqs.Server</c>, F3.5, aveva inizialmente fatto sospettare
/// proprio questa race, ma la causa REALE di quel test era altrove — un difetto di mappatura JSON nel
/// test stesso, non qui; dichiarato per onestà, non nascosto). Prima di questo fix, solo gli
/// <see cref="AppendAsync"/> erano serializzati fra loro: un <see cref="GetAllAsync"/>/
/// <see cref="VerifyIntegrityAsync"/> restava comunque non sincronizzato contro un append concorrente
/// sulla stessa connessione — un rischio reale di per sé, anche senza un caso riprodotto dal vivo.</para>
/// </summary>
public sealed class HashChainedAuditLog : IAuditLog, IDisposable
{
    /// <summary>Hash "genesi" usato come <see cref="AuditEvent.PrevHash"/> del primissimo evento della catena.</summary>
    public const string GenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";

    private readonly SqliteConnection _connection;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);

    /// <summary>Apre (creando se necessario) il database SQLite indicato in <paramref name="options"/>.</summary>
    public HashChainedAuditLog(AuditOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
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
            var prevHash = await GetLastHashAsync(ct).ConfigureAwait(false) ?? GenesisHash;
            var id = Guid.NewGuid().ToString("N");
            var timestamp = DateTime.UtcNow;
            var hash = ComputeHash(prevHash, id, timestamp, draft.Actor, draft.Action, draft.Target,
                draft.InputHash, draft.Outcome, draft.StateBeforeHash, draft.StateAfterHash);

            using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO audit_events
                    (id, timestamp, actor, action, target, input_hash, outcome, state_before_hash, state_after_hash, prev_hash, hash)
                VALUES
                    ($id, $timestamp, $actor, $action, $target, $inputHash, $outcome, $stateBeforeHash, $stateAfterHash, $prevHash, $hash);
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$timestamp", timestamp.ToString("O"));
            cmd.Parameters.AddWithValue("$actor", draft.Actor);
            cmd.Parameters.AddWithValue("$action", draft.Action);
            cmd.Parameters.AddWithValue("$target", draft.Target);
            cmd.Parameters.AddWithValue("$inputHash", (object?)draft.InputHash ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$outcome", draft.Outcome);
            cmd.Parameters.AddWithValue("$stateBeforeHash", (object?)draft.StateBeforeHash ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$stateAfterHash", (object?)draft.StateAfterHash ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$prevHash", prevHash);
            cmd.Parameters.AddWithValue("$hash", hash);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return new AuditEvent(id, timestamp, draft.Actor, draft.Action, draft.Target,
                draft.InputHash, draft.Outcome, draft.StateBeforeHash, draft.StateAfterHash, prevHash, hash);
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

        var expectedPrevHash = GenesisHash;

        foreach (var e in events)
        {
            if (e.PrevHash != expectedPrevHash)
                return false;

            var recomputed = ComputeHash(e.PrevHash, e.Id, e.Timestamp, e.Actor, e.Action, e.Target,
                e.InputHash, e.Outcome, e.StateBeforeHash, e.StateAfterHash);
            if (recomputed != e.Hash)
                return false;

            expectedPrevHash = e.Hash;
        }

        return true;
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

    private static string ComputeHash(
        string prevHash, string id, DateTime timestamp, string actor, string action, string target,
        string? inputHash, string outcome, string? stateBeforeHash, string? stateAfterHash)
    {
        var canonical = string.Join('|',
            prevHash, id, timestamp.ToString("O"), actor, action, target,
            inputHash ?? "", outcome, stateBeforeHash ?? "", stateAfterHash ?? "");
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(bytes);
    }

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
