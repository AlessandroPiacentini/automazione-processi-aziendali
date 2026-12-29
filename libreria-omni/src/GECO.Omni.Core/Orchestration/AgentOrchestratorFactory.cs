using GECO.Omni.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Core;

internal sealed class AgentOrchestratorFactory : IAgentOrchestratorFactory
{
    private readonly IServiceProvider _sp;
    private readonly AgentProfileRegistry _registry;

    public AgentOrchestratorFactory(IServiceProvider sp, AgentProfileRegistry registry)
    {
        _sp = sp;
        _registry = registry;
    }

    public AgentOrchestrator Create(string profileName)
    {
        var definition = _registry.Get(profileName)
            ?? throw new ArgumentException($"Agent profile '{profileName}' is not registered.");
        return Build(Resolve(definition));
    }

    public AgentOrchestrator CreateDefault()
    {
        var definition = _registry.Get("default")
            ?? new AgentProfileDefinition { Name = "default", IncludeAll = true };
        return Build(Resolve(definition));
    }

    private AgentOrchestrator Build(AgentProfile profile) =>
        new(
            _sp.GetRequiredService<IAiResponsesClientResolver>(),
            profile,
            _sp.GetRequiredService<GecoOmniSettings>(),
            _sp.GetRequiredService<IToolExecutionStrategy>(),
            _sp.GetRequiredService<ILogger<AgentOrchestrator>>(),
            _sp.GetService<IAgenticContextProvider>(),
            _sp.GetService<IVectorStoreContextAccessor>(),
            _sp.GetService<AgentExecutionControl>(),
            _sp.GetService<IOrchestratorStateStore>(),
            _sp.GetService<IRunHistoryReader>(),
            _sp.GetServices<IAgentMiddleware>(),
            _sp.GetService<ICapabilityTokenService>());

    private AgentProfile Resolve(AgentProfileDefinition definition, int delegationDepth = 0)
    {
        var allTools = _sp.GetServices<IAgentTool>().ToList();
        var allContributors = _sp.GetServices<IAgentCapabilityContributor>().ToList();

        List<IAgentTool> tools;
        bool selective;

        if (definition.ToolNames is { Length: > 0 })
        {
            var wanted = new HashSet<string>(definition.ToolNames, StringComparer.OrdinalIgnoreCase);
            tools = allTools.Where(t => wanted.Contains(t.ToolName)).ToList();
            selective = true;
        }
        else if (definition.IncludeAll)
        {
            tools = allTools;
            selective = false;
        }
        else
        {
            tools = allTools.Where(t => definition.ToolTypes.Contains(t.GetType())).ToList();
            selective = true;

            if (definition.MaxDelegationDepth is > 0 && delegationDepth < definition.MaxDelegationDepth)
            {
                tools.Add(new DelegateToAgentTool(
                    this, _registry,
                    _sp.GetRequiredService<ILogger<DelegateToAgentTool>>(),
                    _sp.GetRequiredService<IChildSuspensionStore>(),
                    definition.MaxDelegationDepth.Value,
                    delegationDepth));
            }
        }

        var selectedToolNames = new HashSet<string>(
            tools.Select(t => t.ToolName), StringComparer.OrdinalIgnoreCase);

        List<IAgentCapabilityContributor> contributors;
        if (!selective)
        {
            contributors = allContributors;
        }
        else if (definition.ContributorTypes.Count > 0)
        {
            contributors = allContributors
                .Where(c => definition.ContributorTypes.Contains(c.GetType()))
                .ToList();
        }
        else
        {
            contributors = allContributors.Where(c =>
            {
                var assoc = c.AssociatedToolNames;
                if (assoc.Count == 0) return true;
                return assoc.Any(n => selectedToolNames.Contains(n));
            }).ToList();
        }

        return new AgentProfile
        {
            Name = definition.Name,
            Tools = tools,
            Contributors = contributors,
            ToolMap = tools.ToDictionary(t => t.ToolName, StringComparer.OrdinalIgnoreCase),
            Provider = definition.Provider,
            Model = definition.Model,
            SystemInstructions = definition.SystemInstructions,
            ToolUsagePolicy = definition.ToolUsagePolicy,
            MaxTurns = definition.MaxTurns,
            ToolChoice = definition.ToolChoice,
            LowTurnsWarning = definition.LowTurnsWarning,
            LowTurnsThreshold = definition.LowTurnsThreshold,
        };
    }
}
