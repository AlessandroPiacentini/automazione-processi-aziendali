using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Repositories;

/// <summary>
/// Accesso alla timeline senza dover caricare l'intero aggregate Contact, e registrazione di
/// eventi/note generiche (es. dal tool MCP <c>outreach_add_activity</c> o dalla UI) che non
/// corrispondono a una transizione di stato specifica già coperta dai metodi di <see cref="Contact"/>.
/// </summary>
public interface IActivityService
{
    Task<IReadOnlyList<Activity>> GetTimelineAsync(Guid contactId, CancellationToken cancellationToken = default);

    /// <summary>Attività più recenti su tutti i contatti (non solo uno) — per la Dashboard.</summary>
    Task<IReadOnlyList<Activity>> GetRecentAsync(int maxCount, CancellationToken cancellationToken = default);

    /// <summary>
    /// <paramref name="timestamp"/> permette di retrodatare un evento storico (import/reconciliation) invece
    /// di usare il momento corrente — vedi Activity.Create(..., timestamp).
    /// </summary>
    Task<Activity> AddActivityAsync(
        Guid contactId,
        ActivityType type,
        ActivityChannel channel,
        ActivityActor actor,
        string? text = null,
        DateTime? timestamp = null,
        ActivityOutcome? outcome = null,
        string? templateKey = null,
        CallEsito? callEsito = null,
        Guid? decisionId = null,
        CancellationToken cancellationToken = default);

    /// <summary>Rimuove un'activity errata/duplicata — distruttivo e irreversibile (outreach_delete_activity).</summary>
    Task DeleteActivityAsync(Guid activityId, CancellationToken cancellationToken = default);

    /// <summary>Corregge un'activity esistente senza cancellarla e ricrearla — solo i campi passati vengono modificati (outreach_reclassify_activity).</summary>
    Task<Activity> ReclassifyActivityAsync(
        Guid activityId,
        ActivityType? type = null,
        ActivityChannel? channel = null,
        ActivityOutcome? outcome = null,
        string? templateKey = null,
        DateTime? timestamp = null,
        CancellationToken cancellationToken = default);

    /// <summary>Feed globale filtrabile su tutti i contatti, paginato (outreach_list_activities) — per auditare senza aprire i contatti uno per uno.</summary>
    Task<ActivityFeedResult> SearchAsync(
        ActivityType? type = null,
        ActivityActor? actor = null,
        ActivityChannel? channel = null,
        ActivityOutcome? outcome = null,
        DateTime? from = null,
        DateTime? to = null,
        Guid? contactId = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default);
}

public sealed record ActivityFeedResult(IReadOnlyList<Activity> Items, int TotalCount, int Page, int PageSize);
