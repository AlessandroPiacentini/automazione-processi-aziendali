namespace GECO.Omni.Audit;

/// <summary>
/// Audit log append-only con hash-chain (T-00.4.2, CC-2): ogni azione a effetto lascia una traccia
/// inalterabile e verificabile. Nessuna API di modifica/cancellazione — solo <see cref="AppendAsync"/>.
/// </summary>
public interface IAuditLog
{
    /// <summary>Registra un nuovo evento in coda alla catena. Non lancia per errori applicativi dell'azione tracciata (l'esito va in <see cref="AuditEventDraft.Outcome"/>), solo per un fallimento genuino di persistenza.</summary>
    Task<AuditEvent> AppendAsync(AuditEventDraft draft, CancellationToken ct = default);

    /// <summary>Restituisce tutti gli eventi in ordine di inserimento.</summary>
    Task<IReadOnlyList<AuditEvent>> GetAllAsync(CancellationToken ct = default);

    /// <summary>
    /// Ricalcola l'intera catena e confronta ogni hash/prevHash memorizzato con quello atteso.
    /// Restituisce <see langword="true"/> se la catena è intatta, <see langword="false"/> se un
    /// qualsiasi evento è stato alterato (o rimosso/reinserito) dopo la scrittura originale.
    /// </summary>
    Task<bool> VerifyIntegrityAsync(CancellationToken ct = default);

    /// <summary>
    /// Lettura <b>filtrata e paginata</b> della catena, per consultazione — non per verifica: un
    /// sottoinsieme non è una catena verificabile a sé. L'implementazione di default filtra in memoria
    /// su <see cref="GetAllAsync"/>; le implementazioni efficienti (SQLite, Mongo) la sovrascrivono con
    /// una query nativa. Grazie al default, chi implementa già <see cref="IAuditLog"/> non si rompe.
    /// </summary>
    async Task<IReadOnlyList<AuditEvent>> QueryAsync(AuditQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var all = await GetAllAsync(ct).ConfigureAwait(false);
        IEnumerable<AuditEvent> q = all;
        if (!string.IsNullOrEmpty(query.Target)) q = q.Where(e => e.Target == query.Target);
        if (!string.IsNullOrEmpty(query.Action)) q = q.Where(e => e.Action == query.Action);
        if (query.Skip > 0) q = q.Skip(query.Skip);
        if (query.Take > 0) q = q.Take(query.Take);
        return q.ToList();
    }
}
