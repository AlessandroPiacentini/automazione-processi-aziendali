namespace GECO.Omni.Istruttoria;

/// <summary>Un documento caricato in una <see cref="PraticaGenerica"/> — equivalente generico di <c>DocumentoPratica</c> (Cqs.Abstractions). <see cref="TipoDocumentoId"/> è l'id in <c>documenti[]</c> della definizione attiva.</summary>
public sealed record DocumentoGenerico(
    string Id,
    string TipoDocumentoId,
    string NomeFile,
    string FormatoSorgente,
    IReadOnlyList<CampoEstrattoGenerico> Campi);

/// <summary>
/// Una pratica in istruttoria guidata da una definizione di fascicolo — equivalente generico di
/// <c>Pratica</c> (Cqs.Abstractions). <see cref="Variante"/> sostituisce <c>Platea</c>.
/// </summary>
/// <param name="Id">Identificativo della pratica.</param>
/// <param name="TenantId">Il tenant proprietario — sempre da <c>IAgenticContextProvider</c>, mai dagli argomenti di un tool (CLAUDE.md radice).</param>
/// <param name="DefinizioneId">L'id della <c>DefinizioneFascicolo</c> attiva per questa pratica.</param>
/// <param name="Variante">La variante dedotta/dichiarata (spec §3.4) — sostituisce <c>Platea</c> del dominio cablato.</param>
/// <param name="Documenti">I documenti caricati finora sulla pratica.</param>
/// <param name="DataIstruttoria">
/// Punto 2: la data civile di riferimento per ogni
/// confronto temporale della pratica (scadenza documenti, età, anzianità) — un FATTO della pratica,
/// registrato una sola volta alla creazione e mai ricalcolato dall'orologio in seguito.
/// Persistita con la pratica (<c>IPraticaGenericaStore</c>): un audit che rilegge la stessa pratica fra
/// sei mesi rilegge lo stesso valore, mai "oggi" del momento in cui l'audit viene eseguito — altrimenti
/// un esito di scadenza cambierebbe da solo col passare del tempo, la stessa non-riproducibilità che ha
/// giustificato di togliere il potere di blocco al giudice AI (D1.3), un livello più in basso.
/// Obbligatorio, senza default: un default silenzioso reintrodurrebbe esattamente "a volte oggi, a
/// volte no" — fail-loud a ogni punto di costruzione piuttosto che un ripiego implicito sull'orologio.
/// </param>
public sealed record PraticaGenerica(
    string Id,
    string TenantId,
    string DefinizioneId,
    string Variante,
    IReadOnlyList<DocumentoGenerico> Documenti,
    DateOnly DataIstruttoria);
