namespace GECO.Omni.Judge;

/// <summary>Azione decisa da una <see cref="IJudgePolicy"/> in risposta a un verdetto.</summary>
public enum PolicyAction
{
    /// <summary>Registra il verdetto e basta, nessuna azione ulteriore.</summary>
    ReportOnly,

    /// <summary>Blocca l'output, il deploy o il passaggio di fase.</summary>
    Gate,

    /// <summary>Richiede una nuova generazione/esecuzione (fino al numero massimo di retry configurato).</summary>
    Retry,

    /// <summary>Avvia il <c>DiagnosisEngine</c> per la root cause analysis.</summary>
    Diagnose,

    /// <summary>Sospende ed escalation a revisione umana (stile <c>VeracityGate</c>).</summary>
    EscalateHuman,

    /// <summary>Notifica (webhook/canale) senza bloccare l'esecuzione.</summary>
    Alert
}
