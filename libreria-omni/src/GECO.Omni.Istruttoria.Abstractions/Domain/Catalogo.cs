namespace GECO.Omni.Istruttoria;

/// <summary>
/// Catalogo condiviso di documenti: ogni
/// documento dichiarato una volta sola, riusato dalle definizioni prodotto tramite <c>usa:</c> (§3) —
/// risolto da <c>RisolutoreCatalogo</c> (Istruttoria.Core) prima che una <see cref="DefinizioneFascicolo"/>
/// prenda forma. Stessa forma di un elenco <see cref="DocumentoDefinito"/>: un catalogo non ha varianti,
/// checklist, confronti, calcoli o pipeline — quelle restano specifiche di ogni prodotto.
/// <see cref="ConcettiCanonici"/> (Punto 3, `ORDINE-LAVORO-PRODOTTO-CQS.md`, 31 agosto 2026) vive qui,
/// non in un prodotto: quali campi di quali documenti rappresentano lo stesso fatto è una proprietà dei
/// DOCUMENTI, condivisa da chiunque li usi — <c>DefinizioneLoader</c> la porta dentro ogni
/// <see cref="DefinizioneFascicolo"/> che referenzia questo catalogo. <see cref="PolicyClienteComune"/>
/// (Punto Policy Cliente, 31 agosto 2026) segue lo stesso principio: le manopole che ha senso
/// riusare identiche fra più prodotti (tolleranza di confronto, margine scadenza) sono un fatto
/// condiviso, non specifico di un prodotto — stesso rapporto <c>comune/documenti.yaml</c> ↔
/// <c>prodotti/cqs.yaml</c> già in uso per <see cref="ConcettiCanonici"/>.
/// </summary>
public sealed record Catalogo(
    int Schema,
    IReadOnlyList<DocumentoDefinito> Documenti,
    IReadOnlyList<ConcettoCanonico> ConcettiCanonici,
    IReadOnlyList<ManopolaPolicy> PolicyClienteComune);
