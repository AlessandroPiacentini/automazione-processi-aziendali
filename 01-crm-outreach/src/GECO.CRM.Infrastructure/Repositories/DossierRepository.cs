using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class DossierRepository(CrmDbContext dbContext) : IDossierRepository
{
    public Task<Dossier?> GetActiveAsync(Guid aziendaId, Guid? contactId, CancellationToken cancellationToken = default) =>
        dbContext.Dossiers.FirstOrDefaultAsync(d => d.AziendaId == aziendaId && d.ContactId == contactId && !d.IsSuperseded, cancellationToken);

    public async Task<IReadOnlyList<Dossier>> ListVersionsAsync(Guid aziendaId, Guid? contactId, CancellationToken cancellationToken = default) =>
        await dbContext.Dossiers.AsNoTracking()
            .Where(d => d.AziendaId == aziendaId && d.ContactId == contactId)
            .OrderByDescending(d => d.Version)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Dossier>> GetExpiringAsync(int daysAhead, CancellationToken cancellationToken = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(daysAhead);
        return await dbContext.Dossiers.AsNoTracking()
            .Where(d => !d.IsSuperseded && d.ExpiresAt != null && d.ExpiresAt <= cutoff)
            .OrderBy(d => d.ExpiresAt)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(Dossier dossier, CancellationToken cancellationToken = default) =>
        await dbContext.Dossiers.AddAsync(dossier, cancellationToken);
}
