using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

public interface IPlaybookRepository
{
    /// <summary>La versione non-superseded del verticale — quella attiva. Null se il verticale non ha ancora un playbook.</summary>
    Task<Playbook?> GetActivePlaybookAsync(Guid verticalId, CancellationToken cancellationToken = default);

    Task<Playbook?> GetVersionAsync(Guid verticalId, int version, CancellationToken cancellationToken = default);

    /// <summary>Tutte le versioni del verticale, dalla più recente alla più vecchia.</summary>
    Task<IReadOnlyList<Playbook>> ListVersionsAsync(Guid verticalId, CancellationToken cancellationToken = default);

    Task AddAsync(Playbook playbook, CancellationToken cancellationToken = default);
}
