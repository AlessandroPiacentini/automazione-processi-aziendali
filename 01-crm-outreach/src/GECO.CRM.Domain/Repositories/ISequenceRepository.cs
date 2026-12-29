using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Repositories;

public interface ISequenceRepository
{
    Task<Sequence?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Sequence?> GetByKeyAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>La sequenza Attiva del verticale — al più una per costruzione applicativa (non un vincolo DB: nessun criterio di accettazione lo richiede).</summary>
    Task<Sequence?> GetActiveSequenceForVerticalAsync(Guid verticalId, CancellationToken cancellationToken = default);

    /// <summary><paramref name="verticalId"/> null = tutti i verticali (outreach_list_sequences).</summary>
    Task<IReadOnlyList<Sequence>> ListAsync(Guid? verticalId = null, CancellationToken cancellationToken = default);

    Task AddAsync(Sequence sequence, CancellationToken cancellationToken = default);

    Task<SequenceEnrollment?> GetEnrollmentByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>L'iscrizione Attiva del contatto — al più una per l'indice univoco filtrato su SequenceEnrollment.</summary>
    Task<SequenceEnrollment?> GetActiveEnrollmentForContactAsync(Guid contactId, CancellationToken cancellationToken = default);

    /// <summary>Iscrizioni Attiva con NextStepDueAt scaduto — consumate dal motore, al più <paramref name="max"/>.</summary>
    Task<IReadOnlyList<SequenceEnrollment>> GetDueEnrollmentsAsync(DateTime now, int max, CancellationToken cancellationToken = default);

    Task AddEnrollmentAsync(SequenceEnrollment enrollment, CancellationToken cancellationToken = default);

    /// <summary>outreach_list_enrollments e il tab Sequenze in /outreach.</summary>
    Task<SequenceEnrollmentSearchResult> SearchEnrollmentsAsync(SequenceEnrollmentSearchQuery query, CancellationToken cancellationToken = default);

    /// <summary>Tutte le iscrizioni (ogni stato) di una sequenza — per contare attive/completate/interrotte nel tab Sequenze.</summary>
    Task<IReadOnlyList<SequenceEnrollment>> GetEnrollmentsBySequenceAsync(Guid sequenceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// SendJob Inviata generati dal motore per questa sequenza (di qualunque iscrizione) — usato per
    /// "risposte per passo": calcolata dalle Activity di ogni contatto coinvolto, mai
    /// da un contatore denormalizzato.
    /// </summary>
    Task<IReadOnlyList<SendJob>> GetSentJobsForSequenceAsync(Guid sequenceId, CancellationToken cancellationToken = default);
}

public sealed record SequenceEnrollmentSearchQuery(Guid? VerticalId = null, EnrollmentStatus? Status = null, int Page = 1, int PageSize = 25);

public sealed record SequenceEnrollmentSearchResult(IReadOnlyList<SequenceEnrollment> Items, int TotalCount, int Page, int PageSize);
