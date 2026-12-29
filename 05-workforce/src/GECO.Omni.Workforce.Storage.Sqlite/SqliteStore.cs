using Microsoft.Data.Sqlite;

namespace GECO.Omni.Workforce.Storage.Sqlite;

/// <summary>
/// Base degli store SQLite: una connessione per l'intera vita dell'istanza, un solo lock per tutto l'accesso (una
/// <see cref="SqliteConnection"/> non è sicura fra thread), WAL e <c>busy_timeout</c> per convivere con altri processi.
/// </summary>
public abstract class SqliteStore : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>Apre (creando cartella e file se servono) il database e crea lo schema.</summary>
    protected SqliteStore(string databaseFile, string schema)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseFile);
        var full = Path.GetFullPath(databaseFile);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);

        var cs = new SqliteConnectionStringBuilder { DataSource = full, Pooling = false }.ToString();
        _connection = new SqliteConnection(cs);
        _connection.Open();
        Execute("PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 5000; PRAGMA synchronous = FULL;");
        Execute(schema);
    }

    /// <summary>Esegue <paramref name="work"/> con la connessione, in esclusiva.</summary>
    protected async ValueTask<T> WithConnectionAsync<T>(Func<SqliteConnection, T> work, CancellationToken ct)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return work(_connection);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Esegue <paramref name="work"/> in una transazione: commit se finisce, rollback se lancia.</summary>
    protected ValueTask<T> InTransactionAsync<T>(Func<SqliteConnection, SqliteTransaction, T> work, CancellationToken ct) =>
        WithConnectionAsync(c =>
        {
            using var tx = c.BeginTransaction();
            var result = work(c, tx);
            tx.Commit();
            return result;
        }, ct);

    /// <summary>Un comando con parametri <c>$nome</c>.</summary>
    protected static SqliteCommand Command(SqliteConnection c, SqliteTransaction? tx, string sql, params (string Name, object? Value)[] parameters)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    /// <summary>Timestamp come testo ordinabile (ISO 8601 UTC, precisione fissa).</summary>
    protected static string Stamp(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Legge un timestamp scritto da <see cref="Stamp"/>.</summary>
    protected static DateTimeOffset ParseStamp(string text) =>
        DateTimeOffset.Parse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal);

    private void Execute(string sql)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>Chiude la connessione.</summary>
    public void Dispose()
    {
        _connection.Dispose();
        SqliteConnection.ClearPool(_connection);
        _lock.Dispose();
        GC.SuppressFinalize(this);
    }
}
