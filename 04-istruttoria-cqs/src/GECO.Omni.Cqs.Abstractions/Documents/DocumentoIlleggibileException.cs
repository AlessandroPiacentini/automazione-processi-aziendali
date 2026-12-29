namespace GECO.Omni.Cqs;

/// <summary>
/// Un documento non ha prodotto contenuto leggibile durante l'estrazione (gap G5,
/// <c>docs/plans/cqs-readiness-e-certificazione.md</c> §4.4): testo vuoto dopo il parsing (es. una
/// scansione senza OCR), un'immagine non caricabile, o il modello che non restituisce alcun campo.
/// Segnalata esplicitamente — lanciata, non un <see cref="CampoEstratto"/> con valori tutti null
/// come se fosse un esito normale — perché «i fallimenti silenziosi esistono e non si vedono finché
/// non li cerchi con asserzioni vere» (lezione del bug <c>AddDocumentParsers</c> di FASE 10).
/// Vive in <c>Cqs.Abstractions</c>, non <c>Cqs.Core</c>, perché <c>Cqs.Tools</c> (ports-only, mai
/// una dipendenza da <c>Cqs.Core</c>) deve poterla intercettare esplicitamente.
/// </summary>
public sealed class DocumentoIlleggibileException(string documentoFonteId, string motivo)
    : Exception($"Documento '{documentoFonteId}' illeggibile: {motivo}")
{
    /// <summary>Identificativo del documento sorgente che non ha prodotto contenuto leggibile.</summary>
    public string DocumentoFonteId { get; } = documentoFonteId;
}
