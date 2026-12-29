using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class EscalationRepository(CrmDbContext dbContext) : IEscalationRepository
{
    public async Task AddAsync(Escalation escalation, CancellationToken cancellationToken = default) =>
        await dbContext.Escalations.AddAsync(escalation, cancellationToken);

    public async Task<IReadOnlyList<Escalation>> GetOpenAsync(EscalationSeverity? severity = null, CancellationToken cancellationToken = default)
    {
        var query = dbContext.Escalations.AsNoTracking().Where(e => e.Status == EscalationStatus.Aperta);
        if (severity is not null)
        {
            query = query.Where(e => e.Severity == severity);
        }
        return await query.OrderByDescending(e => e.CreatedAt).ToListAsync(cancellationToken);
    }

    public Task<Escalation?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Escalations.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

    public async Task ResolveAsync(Guid id, string resolution, CancellationToken cancellationToken = default)
    {
        var escalation = await dbContext.Escalations.FirstOrDefaultAsync(e => e.Id == id, cancellationToken)
            ?? throw new InvalidOperationException($"Escalation {id} non trovata.");

        escalation.Resolve(resolution);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
