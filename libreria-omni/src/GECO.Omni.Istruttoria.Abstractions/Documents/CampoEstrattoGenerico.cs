namespace GECO.Omni.Istruttoria;

/// <summary>Un riquadro normalizzato 0–1 sulla pagina (spec §4.3) — mai in pixel, mai inventato: <c>null</c> quando la posizione non è disponibile (D4).</summary>
public sealed record RiquadroPagina(int Pagina, double X, double Y, double W, double H);

/// <summary>
/// Provenienza di un campo estratto: da quale documento, con quale riquadro (se disponibile) e su quale
/// porzione di testo sorgente.
/// </summary>
/// <param name="DocumentoId">Il documento da cui il campo è stato estratto.</param>
/// <param name="Riquadro">Il riquadro pagina del testo sorgente, se <see cref="IRiquadroLocator"/> lo trova (D4: <c>null</c> altrimenti, mai inventato).</param>
/// <param name="TestoSorgente">
/// F2.6: la sottostringa esatta che l'estrattore dichiara di aver letto (<c>testo_originale</c>, spec §5)
/// — è ciò che <see cref="IRiquadroLocator"/> cerca per primo. <b>Prima di F2.6 conteneva il valore
/// normalizzato</b> (<see cref="CampoEstrattoGenerico.Valore"/>), non il testo originale: nome e commento
/// erano disallineati dal contenuto reale. Resta <c>null</c> quando l'estrattore non dichiara un
/// <c>testo_originale</c> separato (es. <c>VisionDefinizioneExtractor</c>, che non lo richiede al modello).
/// </param>
/// <param name="MetodoLocalizzazione">
/// F2.6: come <see cref="Riquadro"/> è stato trovato (<see cref="MetodoLocalizzazioneValori"/>) — sempre
/// valorizzato quando una ricerca è stata tentata (incluso <see cref="MetodoLocalizzazioneValori.NonTrovato"/>
/// se non ha trovato nulla), <c>null</c> solo quando nessuna ricerca è stata tentata (campo assente,
/// nessun <see cref="IRiquadroLocator"/> fornito).
/// </param>
public sealed record Provenienza(string DocumentoId, RiquadroPagina? Riquadro, string? TestoSorgente, string? MetodoLocalizzazione = null);

/// <summary>
/// Un campo estratto da un documento (equivalente generico di <c>CampoEstratto</c>, Cqs.Abstractions),
/// con provenienza sempre valorizzata — additivo rispetto al cablato (spec §4.3): <see cref="Provenienza"/>
/// porta anche il riquadro pagina, popolato da <c>IRiquadroLocator</c> (Fase 5) quando disponibile.
/// </summary>
/// <param name="Nome">Nome logico del campo, dal catalogo.</param>
/// <param name="Valore">Il valore letto, o <c>null</c> se il campo è assente dal documento.</param>
/// <param name="Confidence">Confidenza 0-1 dichiarata dall'estrattore.</param>
/// <param name="Provenienza">Documento e riquadro sorgente del valore.</param>
/// <param name="Nota">Testo libero per l'operatore (validatore fallito, riparazione automatica, nota del modello). Non usare per il codice di decisione: vedi <paramref name="Stato"/>.</param>
/// <param name="Stato">
/// F2.2 (22/09): stato tipizzato del campo — <c>TrattamentoValidatoreFormale</c> (Istruttoria.Core) lo
/// valorizza da un validatore fallito; <c>Presente</c> di default (valore letto, nessun problema, o un
/// campo senza validatore dichiarato). Il codice di decisione a valle instrada su questo, non sul prefisso
/// di <paramref name="Nota"/> (che resta testo per l'operatore).
/// </param>
/// <param name="GravitaValidatore">
/// F2.2 (22/09): la gravità dichiarata del validatore che ha prodotto <paramref name="Stato"/> quando non
/// è <c>Presente</c> per estrazione riuscita (<c>"bloccante"</c>/<c>"attenzione"</c>/<c>"informativa"</c>,
/// vocabolario <c>GravitaValori</c>) — <c>null</c> se nessun validatore è fallito su questo campo (incluso
/// il caso di riparazione automatica riuscita, es. codice fiscale: il campo torna <c>Presente</c> senza
/// gravità, non "corretto ma ancora in dubbio").
/// </param>
public sealed record CampoEstrattoGenerico(string Nome, string? Valore, double Confidence, Provenienza Provenienza, string? Nota = null, StatoCampo Stato = StatoCampo.Presente, string? GravitaValidatore = null);
