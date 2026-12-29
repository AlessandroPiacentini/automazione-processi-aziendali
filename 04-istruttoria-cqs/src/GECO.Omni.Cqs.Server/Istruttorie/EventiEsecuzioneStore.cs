using Microsoft.Data.Sqlite;

namespace GECO.Omni.Cqs.Server.Istruttorie;

/// <summary>Un evento SSE registrato per un'esecuzione — <see cref="Id"/> è la sequenza monotona per-esecuzione usata da <c>Last-Event-ID</c> (docs/architettura/api-integrazione.md §3.3).</summary>
public sealed record EventoRegistrato(long Id, string EsecuzioneId, string Tipo, string DatiJson, DateTimeOffset RegistratoIl);

/// <summary>
/// Registro degli eventi SSE per-esecuzione (<c>GET /pratiche/{id}/eventi</c>, "riprende da
/// <c>Last-Event-ID</c>") — SQLite grezzo via <c>Microsoft.Data.Sqlite</c> (stesso pattern di
/// <c>GECO.Omni.Audit.HashChainedAuditLog</c>, non EF Core: è un log append-only a una tabella, non un
/// aggregato con relazioni — usare l'intero schema di <c>Istruttoria.Persistenza</c> per questo sarebbe
/// fuori scala). Non fa parte del modello dati di ADR-04 §6 (quello è generico, questo è specifico
/// dell'host SSE) — collocazione per ADR-12: qui, nel prodotto, non nella libreria.
/// </summary>
public sealed class EventiEsecuzioneStore : IDisposable
{
    private readonly SqliteConnection _connessione;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public EventiEsecuzioneStore(string connectionString)
    {
        _connessione = new SqliteConnection(connectionString);
        _connessione.Open();
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var comando = _connessione.CreateCommand();
        comando.CommandText = """
            CREATE TABLE IF NOT EXISTS eventi_esecuzione (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                esecuzione_id TEXT NOT NULL,
                tipo TEXT NOT NULL,
                dati_json TEXT NOT NULL,
                registrato_il TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_eventi_esecuzione_esecuzione_id ON eventi_esecuzione(esecuzione_id, id);
            """;
        comando.ExecuteNonQuery();
    }

    public async Task<long> RegistraAsync(string esecuzioneId, string tipo, string datiJson, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            await using var comando = _connessione.CreateCommand();
            comando.CommandText = """
                INSERT INTO eventi_esecuzione (esecuzione_id, tipo, dati_json, registrato_il)
                VALUES ($esecuzioneId, $tipo, $datiJson, $registratoIl);
                SELECT last_insert_rowid();
                """;
            comando.Parameters.AddWithValue("$esecuzioneId", esecuzioneId);
            comando.Parameters.AddWithValue("$tipo", tipo);
            comando.Parameters.AddWithValue("$datiJson", datiJson);
            comando.Parameters.AddWithValue("$registratoIl", DateTimeOffset.UtcNow.ToString("O"));
            var risultato = await comando.ExecuteScalarAsync(ct);
            return (long)risultato!;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Gli eventi dell'esecuzione con id strettamente maggiore di <paramref name="dopoId"/> (0 = dall'inizio) — usato sia dalla prima lettura sia dalla ripresa via <c>Last-Event-ID</c>.</summary>
    public async Task<IReadOnlyList<EventoRegistrato>> LeggiDopoAsync(string esecuzioneId, long dopoId, CancellationToken ct = default)
    {
        await using var comando = _connessione.CreateCommand();
        comando.CommandText = """
            SELECT id, esecuzione_id, tipo, dati_json, registrato_il
            FROM eventi_esecuzione
            WHERE esecuzione_id = $esecuzioneId AND id > $dopoId
            ORDER BY id;
            """;
        comando.Parameters.AddWithValue("$esecuzioneId", esecuzioneId);
        comando.Parameters.AddWithValue("$dopoId", dopoId);

        var risultati = new List<EventoRegistrato>();
        await using var lettore = await comando.ExecuteReaderAsync(ct);
        while (await lettore.ReadAsync(ct))
        {
            risultati.Add(new EventoRegistrato(
                lettore.GetInt64(0), lettore.GetString(1), lettore.GetString(2), lettore.GetString(3),
                DateTimeOffset.Parse(lettore.GetString(4))));
        }
        return risultati;
    }

    public void Dispose()
    {
        _connessione.Dispose();
        _lock.Dispose();
    }
}
