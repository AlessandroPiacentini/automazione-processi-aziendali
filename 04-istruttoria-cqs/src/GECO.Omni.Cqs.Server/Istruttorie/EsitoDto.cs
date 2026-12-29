namespace GECO.Omni.Cqs.Server.Istruttorie;

/// <summary>Chiave/valore grezzo di un'evidenza (<c>EsitoIstruttoria.Evidence</c>/<c>Segnalazioni</c>/<c>Informazioni</c>, libreria) — usato per deserializzare le colonne JSON di <c>EsitoPraticaEntity</c> e, da F3.6, come sorgente per <c>Esportazione.CausaEsportazioneDto</c>.</summary>
public sealed record EvidenzaDto(string Chiave, string Valore);

public sealed record EsecuzioneDto(string Id, int Numero, string Tipo, string Stato, DateTimeOffset AvviataIl, DateTimeOffset? ConclusaIl);

public sealed record AvviaIstruttoriaResponseDto(string EsecuzioneId);
