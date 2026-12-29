namespace GECO.Omni.Istruttoria.Core.Esito;

/// <summary>
/// F2.4 (22/09): l'esito derivato da <see cref="DerivatoreEsito"/> — equivalente tipizzato di
/// <c>OutcomeEvent</c> (App.IstruttoriaDemoWeb), ma senza nulla di specifico alla presentazione SSE
/// (niente <c>hil</c>, niente attributi JSON: quello resta all'host).
/// </summary>
/// <param name="Cls">La classe dell'esito (vocabolario chiuso, ADR-13/V-01).</param>
/// <param name="Title">Titolo breve, per famiglia di problema quando <paramref name="Cls"/> non è <see cref="ClasseEsito.Verde"/>.</param>
/// <param name="Reason">La motivazione prosastica — include tutte le cause indipendenti trovate, non solo la prima ("esito uno, cause tutte").</param>
/// <param name="Evidence">Righe a corredo del problema principale (o dell'esito verde).</param>
/// <param name="Segnalazioni">Rilievi a gravità "attenzione" (giudice, confronti, validatori, campi obbligatori) — non cambiano <paramref name="Cls"/>, sempre presenti accanto all'esito.</param>
/// <param name="Informazioni">Rilievi a gravità "informativa" — inclusa la fonte-unica (D1.3: una circostanza, non un difetto) — non cambiano <paramref name="Cls"/>, sempre presenti accanto all'esito.</param>
public sealed record EsitoIstruttoria(
    ClasseEsito Cls,
    string Title,
    string Reason,
    IReadOnlyList<EvidenzaEsito> Evidence,
    IReadOnlyList<EvidenzaEsito> Segnalazioni,
    IReadOnlyList<EvidenzaEsito> Informazioni);
