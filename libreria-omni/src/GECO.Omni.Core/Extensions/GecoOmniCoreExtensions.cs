using GECO.Omni.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GECO.Omni.Core;

public static class GecoOmniCoreExtensions
{
    /// <summary>
    /// Registra tutti i servizi core di GECO.Omni: resolver, dispatcher, orchestratore, profili.
    /// <para>
    /// I settings possono essere configurati inline tramite <paramref name="configureSettings"/>
    /// oppure registrando un'istanza di <see cref="GecoOmniSettings"/> prima di questa chiamata.
    /// </para>
    /// </summary>
    public static IServiceCollection AddGecoOmniCore(
        this IServiceCollection services,
        Action<GecoOmniSettings>? configureSettings = null)
    {
        // Settings — singleton configurabile
        services.TryAddSingleton(_ =>
        {
            var s = new GecoOmniSettings();
            configureSettings?.Invoke(s);
            return s;
        });

        // Context provider di default (no-op) — sostituibile dall'host
        services.TryAddScoped<IAgenticContextProvider, DefaultAgenticContextProvider>();

        // Strategia di esecuzione di default: auto-approve (server-side).
        // L'host desktop sostituisce con un'implementazione interattiva.
        services.TryAddScoped<IToolExecutionStrategy, AutoApproveToolExecutionStrategy>();

        // Conversation state store di default: in-memory.
        services.TryAddSingleton<IConversationStateStore, InMemoryConversationStateStore>();

        // Orchestrator state store di default: in-memory.
        // Sostituire con un'implementazione persistente (Redis, SQL) per survivability al riavvio.
        services.TryAddSingleton<IOrchestratorStateStore, InMemoryOrchestratorStateStore>();

        // Child suspension store: mappa parentCallId → childResumeToken per delegation chains.
        services.TryAddSingleton<IChildSuspensionStore, InMemoryChildSuspensionStore>();

        // Capability token service (T-08.2.2): chiave radice HMAC generata una volta per processo.
        services.TryAddSingleton<ICapabilityTokenService, CapabilityTokenService>();

        // Resolver del client LLM — i provider si registrano separatamente con AddKeyedSingleton.
        services.AddSingleton<IAiResponsesClientResolver, AiResponsesClientResolver>();

        // Vector store context (scoped: una istanza per richiesta / circuito)
        services.AddScoped<IVectorStoreContextAccessor, VectorStoreContextAccessor>();

        // Dispatcher e controllo esecuzione
        services.AddScoped<AgentToolDispatcher>();
        services.AddScoped<AgentExecutionControl>();

        // Registry dei profili (singleton): seeded con AgentProfileDefinition codice,
        // poi sovrascritta dai valori in GecoOmniSettings.Agents.
        services.TryAddSingleton(sp =>
        {
            var registry = new AgentProfileRegistry();
            foreach (var def in sp.GetServices<AgentProfileDefinition>())
                registry.Register(def);

            var settings = sp.GetRequiredService<GecoOmniSettings>();
            foreach (var (name, cfg) in settings.Agents)
            {
                var existing = registry.Get(name);
                registry.Register(MergeConfig(existing, name, cfg));
            }
            return registry;
        });

        // Factory e orchestratore
        services.AddScoped<IAgentOrchestratorFactory, AgentOrchestratorFactory>();
        services.AddScoped<AgentOrchestrator>();

        return services;
    }

    /// <summary>
    /// Definisce in codice un profilo agent nominato. Se lo stesso nome è presente
    /// in <c>GecoOmniSettings.Agents</c>, i campi config sovrascrivono quelli codice.
    /// </summary>
    public static IServiceCollection AddAgentProfile(
        this IServiceCollection services,
        string name,
        Action<AgentProfileBuilder> configure)
    {
        var builder = new AgentProfileBuilder(name);
        configure(builder);
        services.AddSingleton(builder.Build());
        return services;
    }

    // ─── Helpers privati ────────────────────────────────────────────────────

    private static AgentProfileDefinition MergeConfig(
        AgentProfileDefinition? existing, string name, AgentConfiguration cfg)
    {
        var toolChoice = ParseToolChoice(cfg.ToolChoice) ?? existing?.ToolChoice;
        var toolNames = cfg.Tools.Length > 0 ? cfg.Tools : existing?.ToolNames;

        return new AgentProfileDefinition
        {
            Name = name,
            ToolTypes = existing?.ToolTypes ?? [],
            ContributorTypes = existing?.ContributorTypes ?? [],
            ToolNames = toolNames,
            Provider = cfg.Provider ?? existing?.Provider,
            Model = cfg.Model ?? existing?.Model,
            SystemInstructions = cfg.SystemInstructions ?? existing?.SystemInstructions,
            ToolUsagePolicy = cfg.ToolUsagePolicy ?? existing?.ToolUsagePolicy,
            MaxTurns = cfg.MaxTurns,
            ToolChoice = toolChoice,
            IncludeAll = (toolNames is null || toolNames.Length == 0)
                                 && (existing?.ToolTypes is null || existing.ToolTypes.Count == 0)
                                 && (existing?.ContributorTypes is null || existing.ContributorTypes.Count == 0),
            MaxDelegationDepth = existing?.MaxDelegationDepth,
        };
    }

    private static AiToolChoice? ParseToolChoice(string? s) =>
        s?.Trim().ToLowerInvariant() switch
        {
            null or "" => null,
            "auto" => AiToolChoice.Auto,
            "required" => AiToolChoice.Required,
            _ => null,
        };
}
