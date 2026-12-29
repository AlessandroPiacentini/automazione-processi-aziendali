using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class TemplateRepository(CrmDbContext dbContext) : ITemplateRepository
{
    public Task<EmailTemplate?> GetByKeyAsync(string key, CancellationToken cancellationToken = default) =>
        dbContext.EmailTemplates.SingleOrDefaultAsync(t => t.Key == key, cancellationToken);

    public async Task<IReadOnlyList<EmailTemplate>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await dbContext.EmailTemplates.OrderBy(t => t.Key).ToListAsync(cancellationToken);

    public async Task AddAsync(EmailTemplate template, CancellationToken cancellationToken = default) =>
        await dbContext.EmailTemplates.AddAsync(template, cancellationToken);

    public void Remove(EmailTemplate template) => dbContext.EmailTemplates.Remove(template);
}
