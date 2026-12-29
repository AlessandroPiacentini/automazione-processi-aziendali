using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class InboundMessageRepository(CrmDbContext dbContext) : IInboundMessageRepository
{
    public Task<bool> ExistsByImapUidAsync(uint imapUid, CancellationToken cancellationToken = default) =>
        dbContext.InboundMessages.AnyAsync(m => m.ImapUid == imapUid, cancellationToken);

    public async Task AddAsync(InboundMessage message, CancellationToken cancellationToken = default) =>
        await dbContext.InboundMessages.AddAsync(message, cancellationToken);

    public Task<InboundMessage?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.InboundMessages.FirstOrDefaultAsync(m => m.Id == id, cancellationToken);

    public async Task<IReadOnlyList<InboundMessage>> GetRecentAsync(Guid? contactId = null, int maxCount = 50, CancellationToken cancellationToken = default)
    {
        var query = dbContext.InboundMessages.AsQueryable();
        if (contactId.HasValue)
        {
            query = query.Where(m => m.ContactId == contactId.Value);
        }
        return await query.OrderByDescending(m => m.ReceivedAt).Take(maxCount).ToListAsync(cancellationToken);
    }
}
