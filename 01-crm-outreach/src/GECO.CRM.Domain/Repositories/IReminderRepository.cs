using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

public interface IReminderRepository
{
    Task<Reminder?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Promemoria per contatto, più vicini per primi — per la timeline/ContactJourney.</summary>
    Task<IReadOnlyList<Reminder>> GetByContactAsync(Guid contactId, CancellationToken cancellationToken = default);

    /// <summary>Promemoria aperti (opzionalmente con scadenza entro dueBefore), più vicini per primi — per la vista Promemoria/Panoramica e per Claude.</summary>
    Task<IReadOnlyList<Reminder>> GetOpenAsync(DateTime? dueBefore = null, CancellationToken cancellationToken = default);

    Task AddAsync(Reminder reminder, CancellationToken cancellationToken = default);
}
