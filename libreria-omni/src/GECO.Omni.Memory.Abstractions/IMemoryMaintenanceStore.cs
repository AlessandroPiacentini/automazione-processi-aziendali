namespace GECO.Omni.Memory;

/// <summary>Quali memorie un ciclo di eviction può eliminare: devono valere <b>tutte</b> le condizioni.</summary>
/// <param name="ImportanceBelow">Importanza strettamente sotto questo valore.</param>
/// <param name="MaxAccessCount">Al più questo numero di accessi.</param>
/// <param name="CreatedBefore">Create prima di questo istante (le più giovani non si toccano mai).</param>
public sealed record MemoryEvictionCriteria(double ImportanceBelow, int MaxAccessCount, DateTimeOffset CreatedBefore);

/// <summary>Esito della migrazione dei metadati di embedding di un tenant.</summary>
/// <param name="FromProvider">Provider registrato prima della migrazione (null se sconosciuto).</param>
/// <param name="OldDimensions">Dimensione registrata prima (null se sconosciuta).</param>
/// <param name="SecondaryIndexCreated">Se è stato predisposto l'indice vettoriale per la nuova dimensione (best effort: dipende dal backend).</param>
public sealed record EmbeddingMigrationOutcome(string? FromProvider, int? OldDimensions, bool SecondaryIndexCreated);

/// <summary>
/// La porta di manutenzione di un backend di memoria: cosa servono ai servizi periodici (decadimento, eviction,
/// compattazione, migrazione di embedding) senza che conoscano lo schema né il motore sotto. Ogni backend che
/// supporta la manutenzione la implementa (<c>Storage.Sqlite</c> lo fa); chi non la implementa non ha servizi di
/// manutenzione, invece di averli rotti.
/// </summary>
public interface IMemoryMaintenanceStore
{
    /// <summary>Moltiplica per <paramref name="factor"/> l'importanza delle memorie non sostituite e non lette dopo <paramref name="inactiveSince"/>. Restituisce quante ne ha toccate.</summary>
    Task<int> DecayImportanceAsync(string tenantId, double factor, DateTimeOffset inactiveSince, CancellationToken ct = default);

    /// <summary>Elimina le memorie non sostituite che soddisfano <paramref name="criteria"/> e i loro vettori orfani, atomicamente. Restituisce quante ne ha eliminate.</summary>
    Task<int> EvictAsync(string tenantId, MemoryEvictionCriteria criteria, CancellationToken ct = default);

    /// <summary>Recupera spazio e aggiorna le statistiche del tenant (VACUUM/ANALYZE o equivalente).</summary>
    Task CompactAsync(string tenantId, CancellationToken ct = default);

    /// <summary>Registra il nuovo provider/dimensione di embedding e predispone, se può, l'indice per la nuova dimensione. Non rigenera i vettori.</summary>
    Task<EmbeddingMigrationOutcome> MigrateEmbeddingMetadataAsync(string tenantId, string toProvider, int newDimensions, CancellationToken ct = default);
}
