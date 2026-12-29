using System.Collections.Concurrent;
using GECO.Omni.Abstractions;

namespace GECO.Omni.Core;

/// <summary>
/// Profilo agent risolto — configurazione nominale che determina quali tool, contributor,
/// modello e istruzioni usa l'orchestratore. Creato da <see cref="IAgentOrchestratorFactory"/>
/// a partire da una <see cref="AgentProfileDefinition"/>.
/// </summary>
public sealed class AgentProfile
{
    public string Name { get; init; } = "default";
    public IReadOnlyList<IAgentTool> Tools { get; init; } = [];
    public IReadOnlyList<IAgentCapabilityContributor> Contributors { get; init; } = [];

    /// <summary>Chiave provider LLM (es. "openai", "anthropic"). Null = "openai".</summary>
    public string? Provider { get; init; }

    /// <summary>Override del modello. Null = usa <see cref="GecoOmniSettings.Model"/>.</summary>
    public string? Model { get; init; }

    /// <summary>Istruzioni di sistema extra aggiunte al prompt.</summary>
    public string? SystemInstructions { get; init; }

    /// <summary>Strategia uso tool, emessa come sezione dedicata nel system prompt.</summary>
    public string? ToolUsagePolicy { get; init; }

    /// <summary>Override max turni. Null = usa <see cref="AgentConfiguration.MaxTurns"/>.</summary>
    public int? MaxTurns { get; init; }

    /// <summary>Override ToolChoice. Null = Auto.</summary>
    public AiToolChoice? ToolChoice { get; init; }

    /// <summary>
    /// Messaggio iniettato come Developer-role quando mancano <see cref="LowTurnsThreshold"/>
    /// turni al limite. Null = nessun avviso automatico.
    /// </summary>
    public string? LowTurnsWarning { get; init; }

    /// <summary>Turni rimanenti sotto cui viene iniettato <see cref="LowTurnsWarning"/>. Default 5.</summary>
    public int LowTurnsThreshold { get; init; } = 5;

    /// <summary>
    /// Capability token (T-08.2.2) con cui questo profilo è stato spawnato/delegato —
    /// <see langword="null"/> per un profilo radice/non delegato. Verificato da
    /// <see cref="AgentOrchestrator"/> ad ogni dispatch di tool, non solo alla creazione del profilo.
    /// </summary>
    public CapabilityToken? Token { get; init; }

    internal IReadOnlyDictionary<string, IAgentTool> ToolMap { get; init; } =
        new Dictionary<string, IAgentTool>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Definizione memorizzata di un profilo — tipi di tool e contributor da risolvere via DI.
/// Costruita da <see cref="AgentProfileBuilder"/> allo startup, risolta a runtime dalla factory.
/// </summary>
public sealed class AgentProfileDefinition
{
    public string Name { get; init; } = null!;
    public List<Type> ToolTypes { get; init; } = [];
    public List<Type> ContributorTypes { get; init; } = [];

    /// <summary>Filtro tool per <see cref="IAgentTool.ToolName"/> (case-insensitive), da config.</summary>
    public string[]? ToolNames { get; init; }

    /// <summary>Chiave provider LLM. Null = "openai".</summary>
    public string? Provider { get; init; }

    public string? Model { get; init; }
    public string? SystemInstructions { get; init; }
    public string? ToolUsagePolicy { get; init; }
    public int? MaxTurns { get; init; }
    public AiToolChoice? ToolChoice { get; init; }
    public string? LowTurnsWarning { get; init; }
    public int LowTurnsThreshold { get; init; } = 5;

    /// <summary>
    /// Quando true, tutti i tool/contributor registrati vengono inclusi (profilo "default").
    /// </summary>
    public bool IncludeAll { get; init; }

    /// <summary>Profondità massima di delegation. Null = delegation non abilitata.</summary>
    public int? MaxDelegationDepth { get; init; }

    /// <summary>Capability token (T-08.2.2) — vedi <see cref="AgentProfile.Token"/>. Impostato da <c>SpawnAgentTool</c> per i profili ephemeral, mai per quelli statici da configurazione.</summary>
    public CapabilityToken? Token { get; init; }
}

/// <summary>Builder fluente per definire un profilo agent allo startup.</summary>
public sealed class AgentProfileBuilder
{
    internal string Name { get; }
    internal List<Type> ToolTypes { get; } = [];
    internal List<Type> ContributorTypes { get; } = [];

    public string? Provider { get; set; }
    public string? Model { get; set; }
    public string? SystemInstructions { get; set; }
    public string? ToolUsagePolicy { get; set; }
    public int? MaxTurns { get; set; }
    public AiToolChoice? ToolChoice { get; set; }
    public string? LowTurnsWarning { get; set; }
    public int LowTurnsThreshold { get; set; } = 5;
    internal int? MaxDelegationDepth { get; private set; }
    private bool _noTools;

    internal AgentProfileBuilder(string name) => Name = name;

    public AgentProfileBuilder UseProvider(string providerKey)
    {
        Provider = providerKey;
        return this;
    }

    public AgentProfileBuilder AddTool<T>() where T : IAgentTool
    {
        if (!ToolTypes.Contains(typeof(T)))
            ToolTypes.Add(typeof(T));
        return this;
    }

    /// <summary>
    /// Marks the profile as intentionally having no tools (no IncludeAll fallback).
    /// Use this for LLM-only profiles such as distillation/summarisation agents.
    /// </summary>
    public AgentProfileBuilder NoTools()
    {
        _noTools = true;
        return this;
    }

    public AgentProfileBuilder UseDelegation(int maxDepth = 3)
    {
        MaxDelegationDepth = maxDepth;
        return AddTool<DelegateToAgentTool>();
    }

    public AgentProfileBuilder AddContributor<T>() where T : IAgentCapabilityContributor
    {
        if (!ContributorTypes.Contains(typeof(T)))
            ContributorTypes.Add(typeof(T));
        return this;
    }

    internal AgentProfileDefinition Build() => new()
    {
        Name = Name,
        ToolTypes = [.. ToolTypes],
        ContributorTypes = [.. ContributorTypes],
        Provider = Provider,
        Model = Model,
        SystemInstructions = SystemInstructions,
        ToolUsagePolicy = ToolUsagePolicy,
        MaxTurns = MaxTurns,
        ToolChoice = ToolChoice,
        LowTurnsWarning = LowTurnsWarning,
        LowTurnsThreshold = LowTurnsThreshold,
        IncludeAll = !_noTools && ToolTypes.Count == 0 && ContributorTypes.Count == 0,
        MaxDelegationDepth = MaxDelegationDepth,
    };
}

/// <summary>
/// Registro di tutti i profili agent definiti. Singleton. Thread-safe (<see cref="ConcurrentDictionary{TKey,TValue}"/>)
/// perché, oltre alla registrazione allo startup via <c>AddAgentProfile</c>, può essere mutato a
/// runtime da <c>GECO.Omni.Agents.Dynamic</c> (registrazione/deregistrazione scoped a una Work
/// Session, potenzialmente da sessioni concorrenti).
/// </summary>
public sealed class AgentProfileRegistry
{
    private readonly ConcurrentDictionary<string, AgentProfileDefinition> _profiles
        = new(StringComparer.OrdinalIgnoreCase);

    public void Register(AgentProfileDefinition definition) =>
        _profiles[definition.Name] = definition;

    /// <summary>Rimuove un profilo registrato. Restituisce <see langword="true"/> se un profilo con questo nome era presente.</summary>
    public bool Unregister(string name) => _profiles.TryRemove(name, out _);

    public AgentProfileDefinition? Get(string name) =>
        _profiles.GetValueOrDefault(name);

    public bool HasProfiles => _profiles.Count > 0;

    public IReadOnlyCollection<string> ProfileNames => _profiles.Keys.ToArray();
}
