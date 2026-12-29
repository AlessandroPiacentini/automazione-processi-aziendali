using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

public interface IMessageTemplateVersionRepository
{
    Task<MessageTemplateVersion?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task AddAsync(MessageTemplateVersion version, CancellationToken cancellationToken = default);

    /// <summary>Tutte le versioni (ogni braccio, ogni stato) di un TemplateKey, per calcolare il prossimo numero di Version e per lo storico.</summary>
    Task<IReadOnlyList<MessageTemplateVersion>> GetVersionsForTemplateKeyAsync(string templateKey, CancellationToken cancellationToken = default);

    /// <summary>Bracci in TemplateArmStatus.Attivo per un TemplateKey — l'insieme su cui ArmAssigner sceglie.</summary>
    Task<IReadOnlyList<MessageTemplateVersion>> GetActiveArmsAsync(string templateKey, CancellationToken cancellationToken = default);

    /// <summary>Il challenger (braccio ≠ "champion") oggi Attivo per un TemplateKey, se esiste. Usato per rifiutare un secondo challenger.</summary>
    Task<MessageTemplateVersion?> GetActiveChallengerAsync(string templateKey, CancellationToken cancellationToken = default);
}
