using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

/// <summary>Solo append e lettura — niente Update/Delete, per costruzione.</summary>
public interface IAgentDecisionRepository
{
    /// <summary>Persiste subito (SaveChanges interno): l'append deve essere atomico con la lettura di PrevHash, non differibile a un UnitOfWork esterno.</summary>
    Task<AgentDecision> AppendAsync(PendingAgentDecision pending, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AgentDecision>> GetByRunAsync(Guid runId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AgentDecision>> GetByTargetAsync(string target, CancellationToken cancellationToken = default);

    Task<AgentDecision?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>"Perché abbiamo scritto a questa persona?" — unione di GetByTargetAsync("Contact:{id}") e delle decisioni collegate alle sue Activity, in ordine cronologico.</summary>
    Task<IReadOnlyList<AgentDecision>> GetDecisionChainForContactAsync(Guid contactId, CancellationToken cancellationToken = default);

    Task<AgentDecisionChainVerification> VerifyChainAsync(CancellationToken cancellationToken = default);
}

public sealed record AgentDecisionChainVerification(bool Ok, Guid? FirstBrokenId, int CheckedCount);
