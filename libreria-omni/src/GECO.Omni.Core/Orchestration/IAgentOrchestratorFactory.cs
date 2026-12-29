namespace GECO.Omni.Core;

/// <summary>
/// Crea istanze di <see cref="AgentOrchestrator"/> vincolate a uno specifico <see cref="AgentProfile"/>.
/// </summary>
public interface IAgentOrchestratorFactory
{
    /// <summary>Crea un orchestratore per il profilo nominato.</summary>
    AgentOrchestrator Create(string profileName);

    /// <summary>Crea un orchestratore usando il profilo default (tutti i tool registrati).</summary>
    AgentOrchestrator CreateDefault();
}
