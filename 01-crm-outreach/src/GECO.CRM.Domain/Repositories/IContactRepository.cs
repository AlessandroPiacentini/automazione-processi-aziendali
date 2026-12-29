using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

public interface IContactRepository
{
    Task<Contact?> GetByIdAsync(Guid id, bool includeActivities = false, CancellationToken cancellationToken = default);

    Task<ContactSearchResult> SearchAsync(ContactSearchQuery query, CancellationToken cancellationToken = default);

    /// <summary>Match esatto (case-insensitive) sull'email — usato per upsert idempotenti (import) e per correlare bounce/risposte IMAP.</summary>
    Task<Contact?> FindByEmailAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>Chiave di fallback quando l'email non c'è (import): fullName + company, case-insensitive.</summary>
    Task<Contact?> FindByFullNameAndCompanyAsync(string fullName, string? company, CancellationToken cancellationToken = default);

    Task AddAsync(Contact contact, CancellationToken cancellationToken = default);

    void Remove(Contact contact);

    /// <summary>
    /// Cancellazione reale e immediata (non soft — non esiste ancora un flag di archiviazione), per
    /// outreach_delete_contact: rimuove anche SendJob/InboundMessage collegati, che non hanno una FK
    /// cascade configurata (a differenza di Activity/Reminder) e resterebbero orfani altrimenti.
    /// </summary>
    Task RemoveWithDependentsAsync(Guid contactId, CancellationToken cancellationToken = default);
}
