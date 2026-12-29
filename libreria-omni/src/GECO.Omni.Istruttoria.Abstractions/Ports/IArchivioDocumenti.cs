namespace GECO.Omni.Istruttoria;

/// <summary>
/// F3.1 (<c>07-roadmap-work-package.md</c>, ADR-04): archivio del contenuto grezzo dei documenti
/// caricati — filesystem su volume nel POC, object storage in produzione (04-architettura-prodotto.md
/// §1/§7). Separato da <see cref="IPraticaGenericaStore"/> perché i byte di un documento non
/// appartengono al database relazionale della pratica (righe piccole, transazionali) — vanno su un
/// volume/bucket a parte, con lo stesso principio del diagramma dell'architettura (<c>DB</c> e
/// <c>BLOB</c> sono due infrastrutture distinte). Chiave a tre — <c>(tenantId, praticaId, documentoId)</c>
/// — stessa disciplina di <see cref="IPraticaGenericaStore.GetDocumentContentAsync"/> (F2.9: mai una
/// chiave a due, mai un id derivato dal nome file — collisione reale fra pratiche diverse dello stesso
/// tenant).
/// </summary>
public interface IArchivioDocumenti
{
    /// <summary>Legge il contenuto grezzo del documento, o <c>null</c> se non presente in archivio.</summary>
    Task<Stream?> LeggiAsync(string tenantId, string praticaId, string documentoId, CancellationToken ct = default);

    /// <summary>Scrive (crea o sovrascrive) il contenuto grezzo del documento.</summary>
    Task ScriviAsync(string tenantId, string praticaId, string documentoId, Stream contenuto, CancellationToken ct = default);

    /// <summary>Rimuove il contenuto del documento dall'archivio. Nessun errore se non era presente (idempotente).</summary>
    Task EliminaAsync(string tenantId, string praticaId, string documentoId, CancellationToken ct = default);
}
