namespace GECO.CRM.Domain.Enums;

/// <summary>Esito granulare di una call già svolta, registrato su un'activity EsitoCall.</summary>
public enum CallEsito
{
    Vinta,
    InCorso,
    Persa,
    Rimandata,
    NoShow
}
