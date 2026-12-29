using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class MessageTemplateVersionRepository(CrmDbContext dbContext) : IMessageTemplateVersionRepository
{
    public Task<MessageTemplateVersion?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.MessageTemplateVersions.FirstOrDefaultAsync(v => v.Id == id, cancellationToken);

    public async Task AddAsync(MessageTemplateVersion version, CancellationToken cancellationToken = default) =>
        await dbContext.MessageTemplateVersions.AddAsync(version, cancellationToken);

    public async Task<IReadOnlyList<MessageTemplateVersion>> GetVersionsForTemplateKeyAsync(string templateKey, CancellationToken cancellationToken = default) =>
        await dbContext.MessageTemplateVersions.AsNoTracking()
            .Where(v => v.TemplateKey == templateKey)
            .OrderByDescending(v => v.Version)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MessageTemplateVersion>> GetActiveArmsAsync(string templateKey, CancellationToken cancellationToken = default) =>
        await dbContext.MessageTemplateVersions.AsNoTracking()
            .Where(v => v.TemplateKey == templateKey && v.Status == TemplateArmStatus.Attivo)
            .ToListAsync(cancellationToken);

    public Task<MessageTemplateVersion?> GetActiveChallengerAsync(string templateKey, CancellationToken cancellationToken = default) =>
        dbContext.MessageTemplateVersions.FirstOrDefaultAsync(
            v => v.TemplateKey == templateKey && v.Status == TemplateArmStatus.Attivo && v.ExperimentArm != "champion", cancellationToken);
}
