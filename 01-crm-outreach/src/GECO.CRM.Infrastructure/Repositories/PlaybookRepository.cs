using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class PlaybookRepository(CrmDbContext dbContext) : IPlaybookRepository
{
    public Task<Playbook?> GetActivePlaybookAsync(Guid verticalId, CancellationToken cancellationToken = default) =>
        dbContext.Playbooks.FirstOrDefaultAsync(p => p.VerticalId == verticalId && !p.IsSuperseded, cancellationToken);

    public Task<Playbook?> GetVersionAsync(Guid verticalId, int version, CancellationToken cancellationToken = default) =>
        dbContext.Playbooks.FirstOrDefaultAsync(p => p.VerticalId == verticalId && p.Version == version, cancellationToken);

    public async Task<IReadOnlyList<Playbook>> ListVersionsAsync(Guid verticalId, CancellationToken cancellationToken = default)
    {
        return await dbContext.Playbooks
            .Where(p => p.VerticalId == verticalId)
            .OrderByDescending(p => p.Version)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(Playbook playbook, CancellationToken cancellationToken = default) =>
        await dbContext.Playbooks.AddAsync(playbook, cancellationToken);
}
