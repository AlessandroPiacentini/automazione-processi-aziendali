namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Un documento del fascicolo, come descritto nel <c>manifest.json</c> del corpus realistico
/// (<c>data/cqs-demo/corpus/realistico/cqs-corpus/</c>): <see cref="Id"/> è il nome del
/// <see cref="TipoDocumento"/> stesso (un solo documento per tipo per fascicolo, quindi già
/// univoco) — leggibile sia dal codice sia da un LLM a cui viene comunicato in un prompt.
/// <see cref="File"/> è il nome della resa selezionata per questo documento (vedi
/// <see cref="GalleriaCasiLoader"/> per il criterio di scelta), non il campo <c>html</c> del
/// manifest (quest'ultimo esiste solo come rendering di riferimento, non è mai usato come input).
/// </summary>
public sealed record DocumentoGalleria(string Id, TipoDocumento Tipo, string File, string FormatoSorgente);

/// <summary>
/// Un fascicolo del corpus realistico (task <c>cqs-task-consolidamento-dataset.md</c>): dataset
/// canonico unico per le prove end-to-end/acceptance, sostituisce la galleria testuale a 8 casi
/// (<c>data/cqs-demo/casi/</c>, ritirata). Deserializzato da
/// <c>data/cqs-demo/corpus/realistico/cqs-corpus/manifest.json</c> — vedi
/// <see cref="GalleriaCasiLoader"/>.
/// </summary>
public sealed record CasoGalleria(
    string Id,
    Platea Platea,
    string Variante,
    string Titolare,
    string? CodiceFiscale,
    bool IdoneoAtteso,
    string? Note,
    string PraticaIdSuggerito,
    IReadOnlyList<DocumentoGalleria> Documenti);

/// <summary>Un fascicolo caricato dal corpus: la <see cref="Pratica"/> e il contenuto grezzo (binario — PDF/JPEG) di ogni documento, indicizzato per <see cref="DocumentoGalleria.Id"/>.</summary>
public sealed record FascicoloGalleria(Pratica Pratica, IReadOnlyDictionary<string, byte[]> ContenutiDocumenti);
