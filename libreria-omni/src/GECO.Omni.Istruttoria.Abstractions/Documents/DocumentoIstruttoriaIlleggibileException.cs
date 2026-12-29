namespace GECO.Omni.Istruttoria;

/// <summary>
/// Un documento non ha prodotto testo/campi utilizzabili (testo vuoto dopo il parsing, immagine non
/// caricabile, risposta del modello senza campi) — equivalente generico di
/// <c>DocumentoIlleggibileException</c> (Cqs.Abstractions). Vive qui, non in <c>Istruttoria.Core</c>,
/// perché <c>EstraiDocumentoTool</c> (Istruttoria.Tools, ports-only) deve poterla intercettare
/// esplicitamente senza dipendere da Core.
/// </summary>
public sealed class DocumentoIstruttoriaIlleggibileException(string message, Exception? innerException = null)
    : Exception(message, innerException);
