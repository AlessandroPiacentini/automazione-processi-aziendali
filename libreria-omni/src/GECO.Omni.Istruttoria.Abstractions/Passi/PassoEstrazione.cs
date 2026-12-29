namespace GECO.Omni.Istruttoria;

/// <summary>
/// F2.3 (22/09): servizio di passo tipizzato — estrae i campi di un documento secondo lo schema della
/// definizione attiva. Adattatore sottile su <see cref="IDefinizioneDocumentExtractor"/> (la porta vive
/// qui; l'implementazione reale — <c>SchemaGuidedDefinizioneExtractor</c>/<c>VisionDefinizioneExtractor</c>
/// — vive in <c>Istruttoria.Core</c>, iniettata dall'host): esiste come passo separato perché
/// l'orchestratore deterministico (F2.5, in <c>Istruttoria.Core</c>) chiamerà i passi direttamente, senza
/// passare da <c>estrai_documento</c> (IAgentTool/JSON) — <c>EstraiDocumentoTool</c> (Istruttoria.Tools)
/// resta l'adattatore per l'agente, ora un guscio sottile che delega qui il calcolo, come gli altri passi.
/// I passi vivono in Abstractions, non in Core, per lo stesso motivo di <c>ConsolidamentoPratica</c>
/// (F2.1): <c>Istruttoria.Tools</c> è ports-only e non deve mai dipendere da <c>Istruttoria.Core</c>.
/// </summary>
/// <remarks>
/// Lancia <see cref="DocumentoIstruttoriaIlleggibileException"/> se il documento non produce testo/campi
/// utilizzabili — invariato rispetto a <see cref="IDefinizioneDocumentExtractor"/>, non intercettata qui:
/// il chiamante (tool o orchestratore) decide come tradurla (rispettivamente: risultato d'errore tipizzato
/// `illeggibile: true`, o uno stato dell'istruttoria — F2.5).
/// </remarks>
public sealed class PassoEstrazione(IDefinizioneDocumentExtractor extractor)
{
    /// <summary>Ingresso: lo stream del documento, il suo id nella pratica e il nome file originale (per i formati che ne dipendono, es. l'estensione per instradare testo/immagine). Risultato: i campi estratti, tipizzati (<see cref="CampoEstrattoGenerico"/>, con <see cref="StatoCampo"/>/<c>GravitaValidatore</c> già valorizzati, F2.2).</summary>
    public Task<IReadOnlyList<CampoEstrattoGenerico>> EseguiAsync(Stream contenuto, string documentoId, string nomeFile, CancellationToken ct = default) =>
        extractor.EstraiCampiAsync(contenuto, documentoId, nomeFile, ct);
}
