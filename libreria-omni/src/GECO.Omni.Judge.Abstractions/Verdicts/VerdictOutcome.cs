namespace GECO.Omni.Judge;

/// <summary>Esito di un giudizio, sia a livello di singolo criterio che aggregato.</summary>
public enum VerdictOutcome
{
    /// <summary>Il soggetto soddisfa il criterio/la rubrica.</summary>
    Pass,

    /// <summary>Il soggetto non soddisfa il criterio/la rubrica.</summary>
    Fail,

    /// <summary>Soddisfazione parziale.</summary>
    Partial,

    /// <summary>Il judge non è riuscito a formulare un giudizio (errore, evidenze insufficienti, disaccordo panel).</summary>
    Inconclusive
}
