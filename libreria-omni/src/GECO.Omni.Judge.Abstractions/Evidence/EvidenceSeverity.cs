namespace GECO.Omni.Judge;

/// <summary>Severità di una singola evidenza raccolta.</summary>
public enum EvidenceSeverity
{
    /// <summary>Informativa, nessuna anomalia.</summary>
    Info,

    /// <summary>Segnale di attenzione, non necessariamente un problema.</summary>
    Warning,

    /// <summary>Errore rilevato nell'evidenza.</summary>
    Error,

    /// <summary>Condizione critica (es. crash, corruzione dati).</summary>
    Critical
}
