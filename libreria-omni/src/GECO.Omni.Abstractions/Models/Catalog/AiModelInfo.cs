namespace GECO.Omni.Abstractions;

/// <summary>Stato di un modello presso il fornitore.</summary>
public enum AiModelStatus
{
    /// <summary>Disponibile, nessuna data di spegnimento annunciata.</summary>
    Active,
    /// <summary>Ancora chiamabile, ma con una data di spegnimento annunciata (<see cref="AiModelInfo.ShutdownDate"/>).</summary>
    Deprecated,
    /// <summary>Spento: le chiamate falliscono.</summary>
    Retired,
}

/// <summary>
/// Posizionamento nella gamma, dalle descrizioni ufficiali. Serve a ordinare i modelli anche quando la
/// pagina non riporta una valutazione di intelligenza (le pagine dei modelli dal 2026 non la mostrano più).
/// </summary>
public enum AiModelTier
{
    /// <summary>«Most capable» e le versioni «pro» (più calcolo, risposte più precise, più lente e care).</summary>
    Frontier = 0,
    /// <summary>Modello di punta della sua generazione («flagship», «Sol», gpt-4.1, serie o completa).</summary>
    Flagship = 1,
    /// <summary>Equilibrio fra intelligenza e costo («Terra», «mini»).</summary>
    Balanced = 2,
    /// <summary>Alto volume a basso costo («Luna», «nano», gpt-4o-mini).</summary>
    Efficient = 3,
}

/// <summary>Che cosa produce il modello.</summary>
public enum AiModelKind
{
    /// <summary>Genera testo (e, se previsto, chiama strumenti).</summary>
    Text,
    /// <summary>Produce vettori di embedding.</summary>
    Embedding,
}

/// <summary>Modalità di input o di output.</summary>
[Flags]
public enum AiModality
{
    None = 0,
    Text = 1,
    Image = 2,
    Audio = 4,
    File = 8,
    Video = 16,
    Embedding = 32,
}

/// <summary>Endpoint dell'API su cui il modello è disponibile.</summary>
[Flags]
public enum AiEndpoint
{
    None = 0,
    Responses = 1,
    ChatCompletions = 2,
    Batch = 4,
    Realtime = 8,
    /// <summary>Assistants API: spenta dal 26/08/2026 (sostituita da Responses + Conversations); nessuna scheda la riporta.</summary>
    Assistants = 16,
    FineTuning = 32,
    Embeddings = 64,
    /// <summary>Completions legacy (<c>/v1/completions</c>).</summary>
    Completions = 128,
    /// <summary>Agents API (beta dal 10/09/2026).</summary>
    Agents = 256,
}

/// <summary>Funzionalità dell'API supportate dal modello.</summary>
[Flags]
public enum AiModelFeature
{
    None = 0,
    Streaming = 1,
    /// <summary>Output vincolato a uno schema JSON (<c>json_schema</c> strict).</summary>
    StructuredOutputs = 2,
    FunctionCalling = 4,
    /// <summary>Cache automatica del prompt (input ripetuto a tariffa ridotta).</summary>
    PromptCaching = 8,
    /// <summary>Cache esplicita con breakpoint e TTL (da gpt-5.6).</summary>
    ExplicitCaching = 16,
    FineTuning = 32,
    Distillation = 64,
    PredictedOutputs = 128,
    /// <summary>Più agenti nella stessa risposta (beta, gpt-6.1-sol).</summary>
    MultiAgent = 256,
    /// <summary>Il modello scrive codice che chiama gli strumenti (da gpt-5.6).</summary>
    ProgrammaticToolCalling = 512,
}

/// <summary>Strumenti built-in di OpenAI utilizzabili con il modello (Responses API).</summary>
[Flags]
public enum AiBuiltInTool
{
    None = 0,
    WebSearch = 1,
    FileSearch = 2,
    CodeInterpreter = 4,
    ImageGeneration = 8,
    ComputerUse = 16,
    RemoteMcp = 32,
    HostedShell = 64,
    ApplyPatch = 128,
    Skills = 256,
    ToolSearch = 512,
}

/// <summary>Modalità di elaborazione (e di prezzo) disponibili.</summary>
[Flags]
public enum AiProcessingTier
{
    None = 0,
    Default = 1,
    /// <summary>Metà prezzo, più lento, può rispondere 429 per mancanza di risorse.</summary>
    Flex = 2,
    /// <summary>Batch API: metà prezzo, risultati entro 24 ore.</summary>
    Batch = 4,
    /// <summary>Più veloce, prezzo doppio (ha sostituito Priority il 30/07/2026).</summary>
    Fast = 8,
    Ultrafast = 16,
}

/// <summary>Prezzo in USD per 1.000.000 di token, tariffa Standard.</summary>
/// <param name="Input">Input.</param>
/// <param name="CachedInput">Input letto dalla cache; null se il modello non ha una tariffa ridotta.</param>
/// <param name="Output">Output, compresi i token di ragionamento.</param>
/// <param name="CacheWrite">Input scritto in cache (da gpt-5.6); null se la scrittura non costa di più.</param>
/// <param name="LongContext">
/// Vero se oltre 272.000 token di input l'intera richiesta costa ×2 in input (anche in cache) e ×1,5 in output.
/// </param>
public sealed record AiModelPrice(
    decimal Input,
    decimal? CachedInput,
    decimal Output,
    decimal? CacheWrite = null,
    bool LongContext = false)
{
    /// <summary>Soglia del contesto lungo.</summary>
    public const int LongContextThreshold = 272_000;
}

/// <summary>
/// Scheda di un modello: tutto quello che serve per sceglierlo e per chiamarlo correttamente.
/// I dati vengono dalle pagine ufficiali (<see cref="SourceUrl"/>) alla data <see cref="VerifiedOn"/>;
/// i campi che la pagina non riportava sono elencati in <see cref="Unverified"/> e restano null.
/// </summary>
public sealed record AiModelInfo
{
    /// <summary>Identificatore da passare all'API (alias, non snapshot).</summary>
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public string Provider { get; init; } = "openai";
    /// <summary>Famiglia (<c>gpt-6</c>, <c>gpt-5.4</c>, <c>o3</c>…).</summary>
    public required string Family { get; init; }
    public AiModelKind Kind { get; init; } = AiModelKind.Text;
    public AiModelTier Tier { get; init; } = AiModelTier.Flagship;

    /// <summary>Quando usarlo e quando no, in italiano: il riassunto per chi deve scegliere.</summary>
    public required string Description { get; init; }
    /// <summary>La descrizione della pagina ufficiale.</summary>
    public string? OfficialDescription { get; init; }

    public DateOnly? ReleaseDate { get; init; }
    public AiModelStatus Status { get; init; } = AiModelStatus.Active;
    public DateOnly? ShutdownDate { get; init; }
    /// <summary>Sostituto indicato dal fornitore, se il modello è deprecato o spento.</summary>
    public string? Replacement { get; init; }

    /// <summary>Valutazione di intelligenza della pagina modello, da 1 a 5.</summary>
    public int? Intelligence { get; init; }
    /// <summary>Valutazione di velocità della pagina modello, da 1 a 5.</summary>
    public int? Speed { get; init; }

    public int? ContextWindow { get; init; }
    public int? MaxInputTokens { get; init; }
    public int? MaxOutputTokens { get; init; }
    public DateOnly? KnowledgeCutoff { get; init; }

    public AiModality InputModalities { get; init; } = AiModality.Text;
    public AiModality OutputModalities { get; init; } = AiModality.Text;

    /// <summary>Livelli di ragionamento ammessi; vuoto se il modello non ragiona.</summary>
    public IReadOnlyList<AiReasoningEffortLevel> ReasoningEfforts { get; init; } = [];
    /// <summary>Livello usato se la richiesta non lo indica.</summary>
    public AiReasoningEffortLevel? ReasoningDefault { get; init; }
    public AiTemperatureSupport Temperature { get; init; } = AiTemperatureSupport.Always;
    public bool SupportsVerbosity { get; init; }

    public AiEndpoint Endpoints { get; init; }
    public AiModelFeature Features { get; init; }
    public AiBuiltInTool Tools { get; init; }
    public AiProcessingTier ProcessingTiers { get; init; }

    public AiModelPrice? Price { get; init; }

    /// <summary>Snapshot datati disponibili (oltre all'alias <see cref="Id"/>).</summary>
    public IReadOnlyList<string> Snapshots { get; init; } = [];
    /// <summary>Solo per gli embedding: dimensione predefinita del vettore.</summary>
    public int? EmbeddingDimensions { get; init; }

    /// <summary>Limiti e particolarità utili per scegliere.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
    public string? SourceUrl { get; init; }
    public DateOnly VerifiedOn { get; init; }
    /// <summary>Campi che la pagina ufficiale non riportava (e che quindi sono null o dedotti).</summary>
    public IReadOnlyList<string> Unverified { get; init; } = [];

    // ─── Comodità per la scelta ─────────────────────────────────────────────

    public bool SupportsReasoning => ReasoningEfforts.Count > 0;

    /// <summary>Vero se la temperatura si può fissare (per esempio a 0, per estrazioni ripetibili).</summary>
    public bool SupportsTemperature => Temperature != AiTemperatureSupport.Never;

    public bool Supports(AiBuiltInTool tool) => (Tools & tool) == tool;
    public bool Supports(AiModelFeature feature) => (Features & feature) == feature;
    public bool AvailableOn(AiEndpoint endpoint) => (Endpoints & endpoint) == endpoint;
    public bool Accepts(AiModality input) => (InputModalities & input) == input;

    /// <summary>Vero se alla data indicata il modello risponde ancora (non spento).</summary>
    public bool IsUsableOn(DateOnly day) =>
        Status != AiModelStatus.Retired && (ShutdownDate is not { } s || day < s);

    /// <summary>Le regole di chiamata (temperature, livelli, verbosity) usate dai provider.</summary>
    public AiModelCapabilities Capabilities => new()
    {
        Family = Id,
        Temperature = Temperature,
        ReasoningEfforts = ReasoningEfforts,
        SupportsVerbosity = SupportsVerbosity,
    };
}
