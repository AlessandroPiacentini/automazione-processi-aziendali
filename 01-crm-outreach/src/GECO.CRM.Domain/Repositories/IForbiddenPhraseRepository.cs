using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

public interface IForbiddenPhraseRepository
{
    Task AddAsync(ForbiddenPhrase phrase, CancellationToken cancellationToken = default);

    Task<ForbiddenPhrase?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Tutte (attive e disattivate) — per la UI/outreach_list_forbidden_phrases. verticalId null = solo le globali; valorizzato = globali + quelle specifiche di quel verticale.</summary>
    Task<IReadOnlyList<ForbiddenPhrase>> ListAsync(Guid? verticalId = null, CancellationToken cancellationToken = default);

    /// <summary>Solo le attive — quelle che contano per il controllo prima dell'invio (globali + del verticale del contatto).</summary>
    Task<IReadOnlyList<ForbiddenPhrase>> GetActiveAsync(Guid? verticalId, CancellationToken cancellationToken = default);
}
