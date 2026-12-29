namespace GECO.Omni.Cqs;

/// <summary>
/// Estrazione a campi, schema-guided, da un documento non strutturato — con provenienza e
/// confidence per campo (FASE 3 del piano; gap confermato in <c>docs/plans/cqs-demo-ORIENTATION.md</c>,
/// nessuna astrazione equivalente esiste altrove nel repo).
/// </summary>
public interface IDocumentExtractor
{
    /// <summary>
    /// Estrae i campi previsti per <paramref name="tipo"/> dal contenuto del documento.
    /// Ogni <see cref="CampoEstratto"/> restituito porta <paramref name="documentoFonteId"/> come
    /// provenienza.
    /// </summary>
    /// <param name="contenuto">Contenuto grezzo del documento (byte stream, non ancora parsato).</param>
    /// <param name="tipo">Tipo di documento, determina lo schema di campi da applicare.</param>
    /// <param name="documentoFonteId">Identificativo del documento sorgente, riportato su ogni campo estratto.</param>
    /// <param name="nomeFile">
    /// Nome del file originale (es. <c>"busta.pdf"</c>), tipicamente <see cref="DocumentoPratica.NomeFile"/>.
    /// Passato al parser come <c>sourceUri</c> per instradare al parser giusto (PDF/Word/testo) invece di
    /// ripiegare sempre sul primo registrato — gap G2 di <c>docs/plans/cqs-readiness-e-certificazione.md</c>.
    /// </param>
    /// <param name="ct">Token di cancellazione.</param>
    Task<IReadOnlyList<CampoEstratto>> EstraiCampiAsync(
        Stream contenuto, TipoDocumento tipo, string documentoFonteId, string? nomeFile = null, CancellationToken ct = default);
}
