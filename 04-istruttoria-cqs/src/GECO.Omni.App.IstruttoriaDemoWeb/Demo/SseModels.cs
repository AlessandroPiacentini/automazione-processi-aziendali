using System.Text.Json;
using System.Text.Json.Serialization;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Demo;

/// <summary>Provenienza di un valore estratto, per la UI (spec §5.1) — alimenta U5 (valore cliccabile → apre il documento) e il visualizzatore di Fase 7.</summary>
public sealed record ProvenienzaUi(
    [property: JsonPropertyName("docId")] string DocId,
    [property: JsonPropertyName("pagina")] int? Pagina,
    [property: JsonPropertyName("x")] double? X,
    [property: JsonPropertyName("y")] double? Y,
    [property: JsonPropertyName("w")] double? W,
    [property: JsonPropertyName("h")] double? H);

/// <summary>Un singolo campo estratto, per la UI. <see cref="Prov"/> è <c>null</c> quando il riquadro non è disponibile (D4) — U5 degrada a valore non cliccabile.</summary>
public sealed record CampoUi(
    [property: JsonPropertyName("k")] string K,
    [property: JsonPropertyName("v")] string V,
    [property: JsonPropertyName("confidence")] double Confidence,
    [property: JsonPropertyName("warn")] bool Warn,
    [property: JsonPropertyName("prov")] ProvenienzaUi? Prov = null);

/// <summary>Evento <c>doc</c>: un documento della pratica, con i campi realmente estratti.</summary>
public sealed record DocEvent(
    [property: JsonPropertyName("tipo")] string Tipo,
    [property: JsonPropertyName("nome")] string Nome,
    [property: JsonPropertyName("campi")] IReadOnlyList<CampoUi> Campi,
    [property: JsonPropertyName("icona")] string Icona = "doc",
    [property: JsonPropertyName("missing")] bool Missing = false,
    [property: JsonPropertyName("illeggibile")] bool Illeggibile = false);

/// <summary>Evento <c>stage</c>: avanzamento di un nodo della pipeline, indicizzato per <see cref="StageId"/> (id del nodo in <c>pipeline[]</c>) invece che per indice numerico — spec §4.4: con pipeline dinamica un indice non ha significato stabile.</summary>
public sealed record StageEvent(
    [property: JsonPropertyName("stageId")] string StageId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("detail")] string? Detail);

/// <summary>Evento <c>audit</c>: una riga della traccia d'audit, nell'ordine reale in cui è avvenuta.</summary>
public sealed record AuditLineEvent(
    [property: JsonPropertyName("time")] string Time,
    [property: JsonPropertyName("azione")] string Azione,
    [property: JsonPropertyName("esito")] string Esito,
    [property: JsonPropertyName("ok")] bool Ok);

public sealed record EvidenceUi(
    [property: JsonPropertyName("k")] string K,
    [property: JsonPropertyName("v")] string V);

/// <summary>
/// Una riga della checklist documentale (Blocco 1, `docs/plans/ordine-lavoro-demo-vendibile.md`, 2
/// settembre 2026). <see cref="Stato"/>: <c>presente</c> / <c>mancante</c> / <c>scaduto</c> /
/// <c>in-scadenza</c> per un documento richiesto, <c>inatteso</c> per un documento della pratica fuori
/// checklist. <see cref="Dettaglio"/> è <c>null</c> salvo per scaduto/in-scadenza (il motivo con la data
/// reale, dal confronto già valutato).
/// </summary>
public sealed record ChecklistRigaUi(
    [property: JsonPropertyName("docId")] string DocId,
    [property: JsonPropertyName("nome")] string Nome,
    [property: JsonPropertyName("stato")] string Stato,
    [property: JsonPropertyName("dettaglio")] string? Dettaglio);

/// <summary>
/// Evento <c>checklist</c>: la checklist documentale come elenco leggibile — variante dedotta e da quale
/// documento (<see cref="VarianteDedottaDa"/>, <c>null</c> se dalla variante predefinita del prodotto,
/// non da un documento), ogni documento richiesto con lo stato reale (<see cref="Richiesti"/>), i
/// documenti fuori checklist a parte (<see cref="Inattesi"/>, sempre solo attenzione — mai bloccante).
/// </summary>
public sealed record ChecklistEvent(
    [property: JsonPropertyName("variante")] string Variante,
    [property: JsonPropertyName("varianteNome")] string VarianteNome,
    [property: JsonPropertyName("varianteDedottaDa")] string? VarianteDedottaDa,
    [property: JsonPropertyName("richiesti")] IReadOnlyList<ChecklistRigaUi> Richiesti,
    [property: JsonPropertyName("inattesi")] IReadOnlyList<ChecklistRigaUi> Inattesi);

/// <summary>
/// Un passaggio della catena di derivazione di un calcolo di dominio (Blocco 2,
/// `docs/plans/ordine-lavoro-demo-vendibile.md`, 2 settembre 2026). <see cref="Origine"/> è il nome del
/// documento (o "documento, corroborato da altro-documento" se più di uno lo riporta) per un passaggio
/// di INGRESSO, o <c>"calcolato"</c> per un passaggio derivato — mai assente: ogni numero ha un'origine.
/// </summary>
public sealed record PassaggioCalcoloUi(
    [property: JsonPropertyName("nome")] string Nome,
    [property: JsonPropertyName("descrizione")] string Descrizione,
    [property: JsonPropertyName("valore")] string Valore,
    [property: JsonPropertyName("origine")] string Origine);

/// <summary>
/// Evento <c>calcolo</c>: la catena di derivazione di un calcolo di dominio (es. quota cedibile) —
/// passaggi (<see cref="Passaggi"/>, nell'ordine reale: input prima, poi ogni step calcolato), le uscite
/// finali, e <see cref="Motivo"/> se il calcolo è risultato sfavorevole (mai un numero azzerato al posto
/// di un motivo esplicito).
/// </summary>
/// <summary>
/// Una riga del pannello "requisiti assicurativi" (Blocco 3, `docs/plans/ordine-lavoro-demo-vendibile.md`,
/// 2 settembre 2026). <see cref="Stato"/>: <c>superato</c> / <c>violato</c> / <c>non-applicabile</c>
/// (guardia <c>applica_per_variante</c> esclude la platea corrente — mai confuso con "superato") /
/// <c>non-valutabile</c> (guardia indeterminata) / <c>non-concluso</c> (il nodo non ha mai risposto per
/// questo confronto — non dovrebbe accadere se il nodo confronti ha concluso). <see cref="Riferimento"/>
/// è l'articolo di legge citato dalla spiegazione del confronto, o <c>null</c> per un requisito di
/// policy (non di legge).
/// </summary>
public sealed record RequisitoAssicurativoUi(
    [property: JsonPropertyName("nome")] string Nome,
    [property: JsonPropertyName("stato")] string Stato,
    [property: JsonPropertyName("riferimento")] string? Riferimento,
    [property: JsonPropertyName("dettaglio")] string? Dettaglio);

/// <summary>Evento <c>requisiti_assicurativi</c>: il gruppo di controlli art. 54 DPR 180/1950 come blocco unico.</summary>
public sealed record RequisitiAssicurativiEvent(
    [property: JsonPropertyName("righe")] IReadOnlyList<RequisitoAssicurativoUi> Righe);

public sealed record CalcoloEvent(
    [property: JsonPropertyName("calcoloId")] string CalcoloId,
    [property: JsonPropertyName("passaggi")] IReadOnlyList<PassaggioCalcoloUi> Passaggi,
    [property: JsonPropertyName("uscite")] IReadOnlyDictionary<string, string> Uscite,
    [property: JsonPropertyName("motivo")] string? Motivo);

/// <summary>
/// Evento <c>outcome</c>: esito finale, derivato dai dati reali della pratica (mai stringhe fisse).
/// D1.3: <see cref="Cls"/>/<see cref="Title"/>/<see cref="Reason"/>/
/// <see cref="Evidence"/> derivano ora **solo** dai controlli deterministici — il giudice AI non decide
/// più l'esito. <see cref="Segnalazioni"/> (gravità attenzione, es. plausibilità qualifica/importo) e
/// <see cref="Informazioni"/> (gravità informativa, es. campo critico a fonte unica) sono liste separate,
/// sempre presenti accanto all'esito qualunque esso sia — non lo cambiano, un umano le vede comunque.
/// </summary>
public sealed record OutcomeEvent(
    [property: JsonPropertyName("cls")] string Cls,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("evidence")] IReadOnlyList<EvidenceUi> Evidence,
    [property: JsonPropertyName("hil")] bool Hil = true,
    [property: JsonPropertyName("segnalazioni")] IReadOnlyList<EvidenceUi>? Segnalazioni = null,
    [property: JsonPropertyName("informazioni")] IReadOnlyList<EvidenceUi>? Informazioni = null);

/// <summary>Evento <c>error</c> (nome SSE reale: <c>notice</c>, vedi <c>LiveTranslatorGenerico</c>): messaggio amichevole, mai uno stacktrace.</summary>
public sealed record ErrorEvent(
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("retry")] bool Retry = true);

/// <summary>Evento <c>mode</c>: sempre il primo dello stream. Sempre <c>"live"</c> — nessuna riserva registrata, stesso principio di <c>App.CqsDemoWeb</c>.</summary>
public sealed record ModeEvent([property: JsonPropertyName("mode")] string Mode);

/// <summary>Serializzazione JSON condivisa dagli eventi SSE della demo (compatta, invariante di cultura).</summary>
public static class SseJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
}
