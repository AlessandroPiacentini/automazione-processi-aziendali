using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

/// <summary>Storico bounce/risposte grezze da IMAP — la chiave di idempotenza è l'UID IMAP, non riprocessare mai lo stesso messaggio.</summary>
public interface IInboundMessageRepository
{
    Task<bool> ExistsByImapUidAsync(uint imapUid, CancellationToken cancellationToken = default);

    Task AddAsync(InboundMessage message, CancellationToken cancellationToken = default);

    Task<InboundMessage?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Messaggi grezzi più recenti, opzionalmente filtrati per contatto — per audit (outreach_read_inbound).</summary>
    Task<IReadOnlyList<InboundMessage>> GetRecentAsync(Guid? contactId = null, int maxCount = 50, CancellationToken cancellationToken = default);
}
