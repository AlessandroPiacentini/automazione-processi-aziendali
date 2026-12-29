using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Repositories;

public interface IEscalationRepository
{
    Task AddAsync(Escalation escalation, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Escalation>> GetOpenAsync(EscalationSeverity? severity = null, CancellationToken cancellationToken = default);

    Task<Escalation?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Fetch-modifica-salva atomico (come <see cref="IAgentDecisionRepository.AppendAsync"/>), non lasciato al chiamante: risolvere un'escalation non richiede un UnitOfWork esterno.</summary>
    Task ResolveAsync(Guid id, string resolution, CancellationToken cancellationToken = default);
}
