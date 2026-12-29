using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

public interface IAziendaRepository
{
    Task<Azienda?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Azienda?> FindByNormalizedNameAsync(Guid verticalId, string nameNormalized, CancellationToken cancellationToken = default);

    Task<Azienda?> FindByPartitaIvaAsync(string partitaIva, CancellationToken cancellationToken = default);

    Task<Azienda?> FindByEmailDomainAsync(Guid verticalId, string emailDomain, CancellationToken cancellationToken = default);

    Task<AziendaSearchResult> SearchAsync(AziendaSearchQuery query, CancellationToken cancellationToken = default);

    Task AddAsync(Azienda azienda, CancellationToken cancellationToken = default);

    /// <summary>Contatti collegati non in uno stage terminale (NonInTarget/Vinto/Perso) — la base del cap per azienda, G3.</summary>
    Task<int> CountActiveContactsAsync(Guid aziendaId, CancellationToken cancellationToken = default);
}
