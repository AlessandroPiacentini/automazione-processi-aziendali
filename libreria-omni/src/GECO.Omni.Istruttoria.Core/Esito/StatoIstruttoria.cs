namespace GECO.Omni.Istruttoria.Core.Esito;

/// <summary>
/// F2.4 (22/09): i risultati tipizzati dei passi (F2.3, <c>Istruttoria.Abstractions/Passi/</c>) di
/// un'esecuzione, nella forma che <see cref="DerivatoreEsito"/> consuma — equivalente generico e senza
/// SSE dei campi privati che <c>LiveTranslatorGenerico</c> (App.IstruttoriaDemoWeb) accumulava mentre
/// traduceva lo stream dell'agente. Chi costruisce questo record decide come i risultati dei passi
/// diventano questi campi — l'host (agente, traducendo eventi) o il futuro orchestratore deterministico
/// (F2.5, chiamando i passi direttamente): <see cref="DerivatoreEsito"/> non lo sa e non gli interessa.
/// </summary>
/// <param name="Illeggibile">Un documento non ha prodotto testo/campi utilizzabili (<c>DocumentoIstruttoriaIlleggibileException</c>).</param>
/// <param name="IlleggibileDettaglio">Il messaggio dell'eccezione, se <paramref name="Illeggibile"/>.</param>
/// <param name="FormatoNonValido">Un campo ha fallito un validatore a gravità "bloccante" (<see cref="StatoCampo.FormatoNonValido"/>, F2.2).</param>
/// <param name="FormatoNonValidoDettaglio">Nome campo e nota del validatore fallito, se <paramref name="FormatoNonValido"/>.</param>
/// <param name="ConfrontoBloccante">Almeno un confronto violato a gravità bloccante, o un disaccordo/campo obbligatorio mancante bloccante (<c>PassoConfronti</c>, F2.3).</param>
/// <param name="CauseBloccanti">Ogni causa bloccante trovata (non solo la prima) — il titolo dipende dalla famiglia dominante quando sono tutte della stessa.</param>
/// <param name="ConfrontoEvidenza">L'evidenza da mostrare per il problema bloccante (i valori letti dai documenti in disaccordo, o il confronto violato).</param>
/// <param name="NodiNonRisolti">Nomi delle capacità dichiarate attive che non hanno mai raggiunto uno stato terminale in questa esecuzione — mai un esito silenzioso su un controllo mai concluso.</param>
/// <param name="AmlMatch">Esito dello screening AML/PEP (<c>PassoAml</c>), <c>null</c> se lo screening non è attivo per la definizione.</param>
/// <param name="AmlLivello">Livello del match, se <paramref name="AmlMatch"/> è <c>true</c>.</param>
/// <param name="AmlMotivo">Motivo del match, se <paramref name="AmlMatch"/> è <c>true</c>.</param>
/// <param name="Completa">Esito di <c>PassoCompletezza</c>: <c>null</c> se non ancora eseguito, altrimenti se la checklist è soddisfatta.</param>
/// <param name="Mancanti">Documenti mancanti, se <paramref name="Completa"/> è <c>false</c>.</param>
/// <param name="CalcoloMotivo">Non-<c>null</c> se <c>PassoCalcoli</c> ha prodotto un esito sfavorevole (indeterminato o fuori soglia) — il motivo del <c>RisultatoCalcolo</c>.</param>
/// <param name="CalcoloUscite">Le uscite del calcolo, se disponibili (anche con <paramref name="CalcoloMotivo"/> valorizzato: un calcolo indeterminato può comunque avere uscite parziali).</param>
/// <param name="FascicoloGenerato">Il tool <c>genera_fascicolo</c> è stato chiamato — l'agente ha dichiarato conclusa l'istruttoria.</param>
/// <param name="TestoFinaleAgente">Il testo finale dell'agente, se l'istruttoria si è fermata senza <paramref name="FascicoloGenerato"/> e senza altra causa di blocco tracciata.</param>
/// <param name="FonteUnica">Almeno un campo critico è presente su un solo documento (D1.3: una circostanza, non un difetto — mai un esito a sé).</param>
/// <param name="CampiFonteUnica">I nomi dei campi a fonte unica, se <paramref name="FonteUnica"/>.</param>
/// <param name="SegnalazioniGiudice">Rilievi del giudice di coerenza a gravità "attenzione" (<c>PassoCoerenza</c>).</param>
/// <param name="InformazioniGiudice">Rilievi del giudice di coerenza a gravità "informativa".</param>
/// <param name="SegnalazioniConfronti">Confronti violati a gravità "attenzione" (non bloccanti).</param>
/// <param name="InformazioniConfronti">Confronti violati a gravità "informativa".</param>
/// <param name="SegnalazioniValidatori">Campi con un validatore fallito a gravità "attenzione" (<see cref="StatoCampo.DaVerificare"/>, F2.2).</param>
/// <param name="InformazioniValidatori">Campi con un validatore fallito a gravità "informativa" (<c>GravitaValidatore</c> "informativa", F2.2).</param>
/// <param name="DisaccordiInformativi">Disaccordi su campi non critici, non coperti da un confronto dichiarato (Punto 0).</param>
/// <param name="SegnalazioniCampiObbligatori">Campi obbligatori mancanti a gravità "attenzione" (non bloccanti).</param>
/// <param name="InformazioniCampiObbligatori">Campi obbligatori mancanti a gravità "informativa".</param>
/// <param name="InformazioniAml">ADR-15 (F3.9): una voce quando lo screening AML/PEP è dichiarato attivo dalla definizione ma nessun provider è configurato in questo deployment ("non_eseguito", mai taciuto). Parametro TRAILING opzionale (<c>null!</c> di default, come <c>DefinizioneFascicolo.ConcettiCanonici</c>) per non rompere i chiamanti esistenti di questo record.</param>
public sealed record StatoIstruttoria(
    bool Illeggibile,
    string? IlleggibileDettaglio,
    bool FormatoNonValido,
    string? FormatoNonValidoDettaglio,
    bool ConfrontoBloccante,
    IReadOnlyList<CausaBloccante> CauseBloccanti,
    IReadOnlyList<EvidenzaEsito> ConfrontoEvidenza,
    IReadOnlyList<string> NodiNonRisolti,
    bool? AmlMatch,
    string? AmlLivello,
    string? AmlMotivo,
    bool? Completa,
    IReadOnlyList<string> Mancanti,
    string? CalcoloMotivo,
    IReadOnlyDictionary<string, decimal>? CalcoloUscite,
    bool FascicoloGenerato,
    string? TestoFinaleAgente,
    bool FonteUnica,
    IReadOnlyList<string> CampiFonteUnica,
    IReadOnlyList<EvidenzaEsito> SegnalazioniGiudice,
    IReadOnlyList<EvidenzaEsito> InformazioniGiudice,
    IReadOnlyList<EvidenzaEsito> SegnalazioniConfronti,
    IReadOnlyList<EvidenzaEsito> InformazioniConfronti,
    IReadOnlyList<EvidenzaEsito> SegnalazioniValidatori,
    IReadOnlyList<EvidenzaEsito> InformazioniValidatori,
    IReadOnlyList<EvidenzaEsito> DisaccordiInformativi,
    IReadOnlyList<EvidenzaEsito> SegnalazioniCampiObbligatori,
    IReadOnlyList<EvidenzaEsito> InformazioniCampiObbligatori,
    IReadOnlyList<EvidenzaEsito> InformazioniAml = null!)
{
    /// <summary>Uno stato vuoto (nessun passo eseguito) — comodo come punto di partenza per costruire lo stato incrementalmente con <c>with</c>, stesso pattern di <c>PraticaGenerica</c> costruita passo per passo.</summary>
    public static StatoIstruttoria Vuoto { get; } = new(
        false, null, false, null, false, [], [], [],
        null, null, null, null, [], null, null, false, null, false, [],
        [], [], [], [], [], [], [], [], []);
}
