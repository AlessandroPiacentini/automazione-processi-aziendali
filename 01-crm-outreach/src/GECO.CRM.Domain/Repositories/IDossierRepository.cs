using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

public interface IDossierRepository
{
    /// <summary>La versione non-superseded — <paramref name="contactId"/> null = dossier d'azienda, valorizzato = dossier su quella persona specifica.</summary>
    Task<Dossier?> GetActiveAsync(Guid aziendaId, Guid? contactId, CancellationToken cancellationToken = default);

    /// <summary>Tutte le versioni, dalla più recente alla più vecchia.</summary>
    Task<IReadOnlyList<Dossier>> ListVersionsAsync(Guid aziendaId, Guid? contactId, CancellationToken cancellationToken = default);

    /// <summary>Dossier attivi (non superseded) con ExpiresAt entro daysAhead giorni — outreach_list_expiring_dossiers.</summary>
    Task<IReadOnlyList<Dossier>> GetExpiringAsync(int daysAhead, CancellationToken cancellationToken = default);

    Task AddAsync(Dossier dossier, CancellationToken cancellationToken = default);
}
