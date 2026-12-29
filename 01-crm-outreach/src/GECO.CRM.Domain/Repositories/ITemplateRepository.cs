using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

public interface ITemplateRepository
{
    Task<EmailTemplate?> GetByKeyAsync(string key, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EmailTemplate>> GetAllAsync(CancellationToken cancellationToken = default);

    Task AddAsync(EmailTemplate template, CancellationToken cancellationToken = default);

    void Remove(EmailTemplate template);
}
