namespace GECO.Omni.Abstractions;

/// <summary>Criterio di ordinamento dei candidati.</summary>
public enum AiModelPreference
{
    /// <summary>
    /// Più capace prima: attivi prima dei deprecati, poi per fascia (<see cref="AiModelTier"/>), poi per
    /// valutazione di intelligenza dove la pagina la riporta, poi il più recente.
    /// </summary>
    Smartest,
    /// <summary>Più economico prima (prezzo misto 3:1 input/output); a parità, fascia più alta.</summary>
    Cheapest,
    /// <summary>Più veloce prima; a parità, più economico.</summary>
    Fastest,
}

/// <summary>
/// Requisiti per scegliere un modello: tutti i campi valorizzati devono essere soddisfatti.
/// I requisiti su un dato che la scheda non riporta (null) escludono il modello: meglio un candidato
/// in meno che uno scelto su un dato mancante.
/// </summary>
public sealed record AiModelRequirements
{
    public AiModelKind Kind { get; init; } = AiModelKind.Text;
    /// <summary>Strumenti built-in necessari (tutti).</summary>
    public AiBuiltInTool Tools { get; init; }
    /// <summary>Funzionalità necessarie (tutte).</summary>
    public AiModelFeature Features { get; init; }
    /// <summary>Modalità di input necessarie (tutte).</summary>
    public AiModality Input { get; init; }
    /// <summary>Endpoint necessari (tutti).</summary>
    public AiEndpoint Endpoints { get; init; }
    public int? MinContextWindow { get; init; }
    public int? MinOutputTokens { get; init; }
    /// <summary>True: solo modelli che ragionano. False: solo modelli che non ragionano. Null: indifferente.</summary>
    public bool? Reasoning { get; init; }
    /// <summary>Un livello di ragionamento che il modello deve ammettere (es. <see cref="AiReasoningEffortLevel.Max"/>).</summary>
    public AiReasoningEffortLevel? ReasoningEffort { get; init; }
    /// <summary>Serve poter fissare la temperatura (estrazioni ripetibili).</summary>
    public bool NeedsTemperature { get; init; }
    public bool NeedsVerbosity { get; init; }
    public int? MinIntelligence { get; init; }
    public int? MinSpeed { get; init; }
    /// <summary>Prezzo massimo dell'input (USD per 1M token).</summary>
    public decimal? MaxInputPrice { get; init; }
    /// <summary>Prezzo massimo dell'output (USD per 1M token).</summary>
    public decimal? MaxOutputPrice { get; init; }
    public AiProcessingTier ProcessingTiers { get; init; }
    /// <summary>Il modello deve rispondere ancora a questa data (default: oggi).</summary>
    public DateOnly? UsableOn { get; init; }
    /// <summary>False: esclude anche i modelli deprecati ancora attivi.</summary>
    public bool IncludeDeprecated { get; init; } = true;
}
