namespace GECO.Omni.Judge;

/// <summary>Stato del ciclo di vita di un <see cref="CaseFile"/>.</summary>
public enum CaseStatus
{
    /// <summary>Caso aperto, in attesa o in corso di raccolta evidenze.</summary>
    Open,

    /// <summary>Caso adjudicato: almeno un verdetto è stato emesso sulle evidenze accumulate.</summary>
    Adjudicated,

    /// <summary>Caso in escalation verso revisione umana.</summary>
    Escalated,

    /// <summary>Caso chiuso definitivamente.</summary>
    Closed
}
