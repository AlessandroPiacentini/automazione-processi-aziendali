using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class AziendaRepository(CrmDbContext dbContext) : IAziendaRepository
{
    private static readonly Stage[] TerminalStages = [Stage.NonInTarget, Stage.Vinto, Stage.Perso];

    public Task<Azienda?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Aziende.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

    public Task<Azienda?> FindByNormalizedNameAsync(Guid verticalId, string nameNormalized, CancellationToken cancellationToken = default) =>
        dbContext.Aziende.FirstOrDefaultAsync(a => a.VerticalId == verticalId && a.NameNormalized == nameNormalized, cancellationToken);

    public Task<Azienda?> FindByPartitaIvaAsync(string partitaIva, CancellationToken cancellationToken = default) =>
        dbContext.Aziende.FirstOrDefaultAsync(a => a.PartitaIva == partitaIva, cancellationToken);

    public Task<Azienda?> FindByEmailDomainAsync(Guid verticalId, string emailDomain, CancellationToken cancellationToken = default) =>
        dbContext.Aziende.FirstOrDefaultAsync(a => a.VerticalId == verticalId && a.EmailDomain == emailDomain, cancellationToken);

    public async Task<AziendaSearchResult> SearchAsync(AziendaSearchQuery query, CancellationToken cancellationToken = default)
    {
        var filtered = dbContext.Aziende.AsQueryable();

        if (query.VerticalId is not null)
        {
            filtered = filtered.Where(a => a.VerticalId == query.VerticalId);
        }
        if (query.Status is not null)
        {
            filtered = filtered.Where(a => a.Status == query.Status);
        }
        if (query.MinFitScore is not null)
        {
            filtered = filtered.Where(a => a.FitScore >= query.MinFitScore);
        }
        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var pattern = $"%{query.SearchText.Trim()}%";
            filtered = filtered.Where(a => EF.Functions.Like(a.Name, pattern));
        }

        var totalCount = await filtered.CountAsync(cancellationToken);

        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);

        var items = await filtered
            .OrderByDescending(a => a.FitScore)
            .ThenBy(a => a.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new AziendaSearchResult(items, totalCount, page, pageSize);
    }

    public async Task AddAsync(Azienda azienda, CancellationToken cancellationToken = default) =>
        await dbContext.Aziende.AddAsync(azienda, cancellationToken);

    public Task<int> CountActiveContactsAsync(Guid aziendaId, CancellationToken cancellationToken = default) =>
        dbContext.Contacts.CountAsync(c => c.AziendaId == aziendaId && !TerminalStages.Contains(c.Stage), cancellationToken);
}
