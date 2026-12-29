namespace GECO.Omni.Cqs.Server.Correzioni;

public sealed record CreaCorrezioneRequest(string DocumentoId, string Campo, string Valore, string Motivazione);

public sealed record CorrezioneDto(
    long Id,
    string? DocumentoId,
    string NomeCampo,
    string? ValoreOriginale,
    string ValoreCorretto,
    string Motivazione,
    string Autore,
    DateTimeOffset Data);

public sealed record CorrezioneAccettataDto(string EsecuzioneId);
