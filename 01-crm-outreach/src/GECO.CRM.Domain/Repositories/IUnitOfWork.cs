namespace GECO.CRM.Domain.Repositories;

/// <summary>
/// Punto di commit condiviso: repository e servizi operano sullo stesso DbContext per-scope, ma
/// chi orchestra l'operazione decide quando persistere (es. l'importer batcha centinaia di scritture
/// in un solo SaveChanges).
/// </summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
