namespace GECO.Omni.Cqs.Server.Esportazione;

/// <summary>
/// Busta di esportazione completa di una pratica (F3.6) — conforme a
/// <c>docs/api/esito-pratica.v1.schema.json</c> (JSON Schema 2020-12, <c>additionalProperties: false</c>
/// a ogni livello: la forma qui SOSTITUISCE quella parziale di F3.2, non la estende). Il naming policy
/// globale (<c>Program.cs</c>, <c>JsonNamingPolicy.SnakeCaseLower</c>) converte questi nomi PascalCase
/// nel loro equivalente snake_case dello schema — nessun <c>[JsonPropertyName]</c> manuale necessario,
/// stesso principio già in uso per tutti gli altri DTO di questo host.
/// </summary>
public sealed record EsportazioneEsitoDto(
    string VersioneSchema,
    string PraticaId,
    string? RiferimentoEsterno,
    string Tenant,
    DefinizioneEsportazioneDto Definizione,
    PolicyEsportazioneDto Policy,
    ModelloEsportazioneDto Modello,
    VarianteEsportazioneDto Variante,
    DateOnly DataIstruttoria,
    EsecuzioneEsportazioneDto Esecuzione,
    IReadOnlyList<DocumentoEsportazioneDto> Documenti,
    IReadOnlyList<ControlloEsportazioneDto> Controlli,
    IReadOnlyList<PassoEsportazioneDto> Passi,
    IReadOnlyList<CalcoloEsportazioneDto> Calcoli,
    EsitoEsportazioneDto Esito,
    IReadOnlyList<CorrezioneEsportazioneDto> Correzioni,
    DecisioneEsportazioneDto? Decisione);

public sealed record DefinizioneEsportazioneDto(string Id, string Versione, string ImprontaSha256);

public sealed record PolicyEsportazioneDto(string Versione, string ImprontaSha256);

/// <summary>§4 "blocco Onesta": <see cref="ResidenzaDichiarata"/> non è mai più ottimista della configurazione reale — <c>ServerOptions.Llm.ResidenzaDichiarata</c>, "non dichiarata" se non configurata (mai un default ottimistico non misurato).</summary>
public sealed record ModelloEsportazioneDto(string Provider, string Nome, string? Deployment, string ResidenzaDichiarata);

public sealed record VarianteEsportazioneDto(string Id, string Origine);

public sealed record EsecuzioneEsportazioneDto(string Id, int Numero, string Tipo, DateTimeOffset AvviataIl, DateTimeOffset? ConclusaIl, string VersioneProdotto);

public sealed record RiquadroEsportazioneDto(decimal X, decimal Y, decimal W, decimal H);

public sealed record CampoEsportazioneDto(
    string Nome, string? Valore, string? ValoreEstratto, string? TestoOriginale, decimal Confidenza,
    string Stato, string TipoFonte, int? Pagina, RiquadroEsportazioneDto? Riquadro, string? MetodoLocalizzazione, string? Nota);

public sealed record DocumentoEsportazioneDto(
    string Id, string Tipo, string? TipoOrigine, string NomeFile, int? Pagine, string Sha256,
    string StatoLettura, string? MotivoIlleggibile, IReadOnlyList<CampoEsportazioneDto> Campi);

/// <summary>
/// F3.6, gap dichiarato: l'orchestratore generico (<c>OrchestratoreIstruttoria</c>) non espone oggi
/// controlli/confronti a grana fine nel proprio flusso di eventi pubblico — solo l'esito aggregato per
/// passo (<see cref="PassoEsportazioneDto"/>). Popolare questo elenco per davvero richiederebbe una
/// nuova capacità nel motore generico (candidato a promozione in libreria al secondo consumatore,
/// ADR-12) — fuori scopo di questo WP. L'array resta vuoto — valido per lo schema (nessun
/// <c>minItems</c>), dichiarato qui e nel rapporto, non un dato finto.
/// </summary>
public sealed record ControlloEsportazioneDto(string Id, string Nome, string Esito, string Gravita, string? Famiglia, string? Dettaglio, IReadOnlyList<string> Campi, IReadOnlyList<string> Documenti);

public sealed record PassoEsportazioneDto(string Passo, string Stato, string? Motivo, int? DurataMs);

/// <summary>
/// F3.6, gap dichiarato: <c>Passaggi</c> (la disclosure passo-passo del calcolo, "in chiaro") non è
/// oggi popolabile dalla pipeline — <c>EsitoIstruttoria</c> espone solo le <c>Uscite</c> finali
/// (evidenza chiave/valore), non i passaggi intermedi. F4.11 ("preventivo") costruirà una disclosure
/// dedicata per il proprio calcolo del quinto — questo WP non la anticipa. Elenco vuoto, valido per lo
/// schema, dichiarato.
/// </summary>
public sealed record PassaggioCalcoloDto(string Nome, string Descrizione, string Valore, string? Origine);

public sealed record CalcoloEsportazioneDto(string Id, IReadOnlyList<PassaggioCalcoloDto> Passaggi, IReadOnlyDictionary<string, string> Uscite, string? Motivo);

/// <summary>
/// <c>Gravita</c>/<c>Famiglia</c>/<c>Riferimenti</c> non hanno una fonte nella libreria oggi
/// (<c>EvidenzaEsito</c> è solo <c>Chiave</c>/<c>Valore</c>) — restano <c>null</c>/vuoti, mai finti.
/// </summary>
public sealed record CausaEsportazioneDto(string Codice, string? Famiglia, string? Gravita, string Messaggio, IReadOnlyList<string> Riferimenti);

public sealed record EsitoEsportazioneDto(string Classe, string Titolo, string Motivazione, IReadOnlyList<CausaEsportazioneDto> Cause, IReadOnlyList<CausaEsportazioneDto> Segnalazioni, IReadOnlyList<CausaEsportazioneDto> Informazioni);

public sealed record CorrezioneEsportazioneDto(string DocumentoId, string Campo, string? ValoreOriginale, string? ValoreCorretto, string Autore, DateTimeOffset Data, string Motivazione, string? EsecuzioneRicalcoloId);

public sealed record DecisioneEsportazioneDto(string Esito, string Autore, DateTimeOffset Data, string Motivazione, string? EsecuzioneId);
