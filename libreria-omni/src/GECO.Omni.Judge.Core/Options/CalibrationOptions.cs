namespace GECO.Omni.Judge.Core;

/// <summary>Configurazione della calibrazione della confidenza (§7, step 8 — E13).</summary>
public sealed class CalibrationOptions
{
    /// <summary>Numero massimo di feedback recenti considerati per l'agreement rate (finestra mobile).</summary>
    public int FeedbackWindow { get; set; } = 50;

    /// <summary>Numero minimo di feedback su un singolo criterio perché il suo rate specifico prevalga su quello di rubrica.</summary>
    public int MinCriterionFeedbackCount { get; set; } = 10;

    /// <summary>Rate minimo dopo il clamp (evita di azzerare completamente la confidenza).</summary>
    public double MinRate { get; set; } = 0.1;

    /// <summary>Rate massimo dopo il clamp.</summary>
    public double MaxRate { get; set; } = 1.0;
}
