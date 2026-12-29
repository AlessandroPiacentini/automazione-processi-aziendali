using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class ReminderRepository(CrmDbContext dbContext) : IReminderRepository
{
    public Task<Reminder?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Reminders.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Reminder>> GetByContactAsync(Guid contactId, CancellationToken cancellationToken = default)
    {
        return await dbContext.Reminders
            .Where(r => r.ContactId == contactId)
            .OrderBy(r => r.DueDate)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Reminder>> GetOpenAsync(DateTime? dueBefore = null, CancellationToken cancellationToken = default)
    {
        var query = dbContext.Reminders.Where(r => r.Status == ReminderStatus.Aperto);
        if (dueBefore.HasValue)
        {
            query = query.Where(r => r.DueDate <= dueBefore.Value);
        }
        return await query.OrderBy(r => r.DueDate).ToListAsync(cancellationToken);
    }

    public async Task AddAsync(Reminder reminder, CancellationToken cancellationToken = default) =>
        await dbContext.Reminders.AddAsync(reminder, cancellationToken);
}
