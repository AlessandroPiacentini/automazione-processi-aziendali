using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class ContactRepository(CrmDbContext dbContext) : IContactRepository
{
    public async Task<Contact?> GetByIdAsync(Guid id, bool includeActivities = false, CancellationToken cancellationToken = default)
    {
        var query = dbContext.Contacts.AsQueryable();
        if (includeActivities)
        {
            query = query.Include(c => c.Activities);
        }

        return await query.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
    }

    public async Task<ContactSearchResult> SearchAsync(ContactSearchQuery query, CancellationToken cancellationToken = default)
    {
        var filtered = dbContext.Contacts.AsQueryable();

        if (query.Stage is not null)
        {
            filtered = filtered.Where(c => c.Stage == query.Stage);
        }

        if (query.EmailStatus is not null)
        {
            filtered = filtered.Where(c => c.EmailStatus == query.EmailStatus);
        }

        if (!string.IsNullOrWhiteSpace(query.Segment))
        {
            filtered = filtered.Where(c => c.Segment == query.Segment);
        }

        if (query.LinkedInStatus is not null)
        {
            filtered = filtered.Where(c => c.LinkedInStatus == query.LinkedInStatus);
        }

        if (query.Source is not null)
        {
            filtered = filtered.Where(c => c.Source == query.Source);
        }

        if (!string.IsNullOrWhiteSpace(query.Owner))
        {
            filtered = filtered.Where(c => c.Owner == query.Owner);
        }

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var pattern = $"%{query.SearchText.Trim()}%";
            filtered = filtered.Where(c =>
                EF.Functions.Like(c.Company, pattern) ||
                EF.Functions.Like(c.FullName, pattern) ||
                (c.Email != null && EF.Functions.Like(c.Email, pattern)));
        }

        if (query.WithoutEmail)
        {
            filtered = filtered.Where(c => c.Email == null || c.Email == string.Empty);
        }

        if (query.HasOpenReminder)
        {
            filtered = filtered.Where(c => dbContext.Reminders.Any(r => r.ContactId == c.Id && r.Status == ReminderStatus.Aperto));
        }

        if (query.HasEmailNeverSent)
        {
            filtered = filtered.Where(c =>
                c.Email != null && c.Email != string.Empty &&
                !dbContext.Activities.Any(a => a.ContactId == c.Id && a.Type == ActivityType.EmailInviata));
        }

        if (query.VerticalId is not null)
        {
            filtered = filtered.Where(c => c.VerticalId == query.VerticalId);
        }

        if (query.AziendaId is not null)
        {
            filtered = filtered.Where(c => c.AziendaId == query.AziendaId);
        }

        filtered = query.SavedFilter switch
        {
            SavedContactFilter.DaScrivere => filtered.WhereDaScrivere(dbContext),
            SavedContactFilter.InAttesaRisposta => filtered.Where(c =>
                dbContext.Activities.Any(a => a.ContactId == c.Id && (a.Type == ActivityType.EmailInviata || a.Type == ActivityType.DmInviato)) &&
                c.Stage != Stage.Risposto && c.Stage != Stage.CallFissata),
            SavedContactFilter.Caldi => filtered.Where(c =>
                dbContext.Activities.Any(a => a.ContactId == c.Id &&
                    (a.Type == ActivityType.EmailRisposta || a.Type == ActivityType.DmRisposta) &&
                    (a.Outcome == ActivityOutcome.Positiva || a.Outcome == ActivityOutcome.Referral)) &&
                c.Stage != Stage.CallFissata),
            SavedContactFilter.BounceDaCorreggere => filtered.Where(c => c.EmailStatus == EmailStatus.Bounced),
            _ => filtered
        };

        var totalCount = await filtered.CountAsync(cancellationToken);

        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);

        // Ordinamento: se l'utente ha chiesto una colonna esplicita (DataTable) la
        // rispettiamo; altrimenti resta la priorità operativa di default — chi
        // ha già risposto/accettato va visto per primo, i contatti chiusi (Vinto/Perso/NonInTarget) in
        // fondo, perché non serve tornarci sopra ogni giorno.
        var ordered = query.SortKey switch
        {
            "name" => query.SortDescending ? filtered.OrderByDescending(c => c.FullName) : filtered.OrderBy(c => c.FullName),
            "company" => query.SortDescending ? filtered.OrderByDescending(c => c.Company) : filtered.OrderBy(c => c.Company),
            "stage" => query.SortDescending ? filtered.OrderByDescending(c => c.Stage) : filtered.OrderBy(c => c.Stage),
            "updated" => query.SortDescending ? filtered.OrderByDescending(c => c.UpdatedAt) : filtered.OrderBy(c => c.UpdatedAt),
            _ => filtered
                .OrderBy(c =>
                    c.Stage == Stage.CallFissata ? 0 :
                    c.Stage == Stage.Risposto ? 1 :
                    c.Stage == Stage.Accettato ? 2 :
                    c.Stage == Stage.Contattato ? 3 :
                    c.Stage == Stage.Nuovo ? 4 :
                    5)
                .ThenBy(c => c.Company)
                .ThenBy(c => c.FullName)
        };

        var items = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var ids = items.Select(c => c.Id).ToList();

        var lastActivityByContact = (await dbContext.Activities
                .Where(a => ids.Contains(a.ContactId))
                .ToListAsync(cancellationToken))
            .GroupBy(a => a.ContactId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.Timestamp).First());

        var nextReminderByContact = (await dbContext.Reminders
                .Where(r => ids.Contains(r.ContactId) && r.Status == ReminderStatus.Aperto)
                .ToListAsync(cancellationToken))
            .GroupBy(r => r.ContactId)
            .ToDictionary(g => g.Key, g => g.OrderBy(r => r.DueDate).First());

        var nextCallByContact = (await dbContext.Activities
                .Where(a => ids.Contains(a.ContactId) && a.Type == ActivityType.CallFissata)
                .ToListAsync(cancellationToken))
            .GroupBy(a => a.ContactId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.Timestamp).First());

        var aziendaIds = items.Where(c => c.AziendaId is not null).Select(c => c.AziendaId!.Value).Distinct().ToList();
        var aziendeById = (await dbContext.Aziende
                .Where(a => aziendaIds.Contains(a.Id))
                .ToListAsync(cancellationToken))
            .ToDictionary(a => a.Id);
        var aziendaByContact = items
            .Where(c => c.AziendaId is not null && aziendeById.ContainsKey(c.AziendaId!.Value))
            .ToDictionary(c => c.Id, c => aziendeById[c.AziendaId!.Value]);

        return new ContactSearchResult(items, totalCount, page, pageSize, lastActivityByContact, nextReminderByContact, nextCallByContact, aziendaByContact);
    }

    public Task<Contact?> FindByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return dbContext.Contacts
            .Where(c => c.Email != null && c.Email.ToLower() == normalized)
            .OrderBy(c => c.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<Contact?> FindByFullNameAndCompanyAsync(string fullName, string? company, CancellationToken cancellationToken = default)
    {
        var normalizedName = fullName.Trim().ToLowerInvariant();
        var normalizedCompany = (company ?? string.Empty).Trim().ToLowerInvariant();
        return dbContext.Contacts
            .Where(c => c.FullName.ToLower() == normalizedName && (c.Company ?? string.Empty).ToLower() == normalizedCompany)
            .OrderBy(c => c.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task AddAsync(Contact contact, CancellationToken cancellationToken = default) =>
        await dbContext.Contacts.AddAsync(contact, cancellationToken);

    public void Remove(Contact contact) => dbContext.Contacts.Remove(contact);

    public async Task RemoveWithDependentsAsync(Guid contactId, CancellationToken cancellationToken = default)
    {
        await dbContext.SendJobs.Where(j => j.ContactId == contactId).ExecuteDeleteAsync(cancellationToken);
        await dbContext.InboundMessages.Where(m => m.ContactId == contactId).ExecuteDeleteAsync(cancellationToken);
        await dbContext.Contacts.Where(c => c.Id == contactId).ExecuteDeleteAsync(cancellationToken);
    }
}
