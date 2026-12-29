namespace GECO.Omni.Cqs.Server.Decisioni;

/// <summary>Vocabolario chiuso dell'esito di una decisione (docs/architettura/api-integrazione.md §3.4).</summary>
public static class EsitoDecisioneValori
{
    public const string Approvata = "approvata";
    public const string Respinta = "respinta";
    public const string IntegrazioneRichiesta = "integrazione_richiesta";
    public static readonly IReadOnlyList<string> Tutti = [Approvata, Respinta, IntegrazioneRichiesta];
}

public sealed record CreaDecisioneRequest(string Esito, string? Motivazione);

public sealed record DecisioneDto(string Id, string EsecuzioneId, string Esito, string? Motivazione, string Autore, DateTimeOffset Data);
