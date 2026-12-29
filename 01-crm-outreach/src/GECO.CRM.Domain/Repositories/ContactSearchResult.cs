using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

public sealed record ContactSearchResult(
    IReadOnlyList<Contact> Items,
    int TotalCount,
    int Page,
    int PageSize,
    /// <summary>Ultima Activity per contatto della pagina corrente (colonna "Ultima attività") — solo per gli Id restituiti in Items, non l'intera tabella.</summary>
    IReadOnlyDictionary<Guid, Activity>? LastActivityByContact = null,
    /// <summary>Promemoria aperto più vicino per contatto della pagina corrente (colonna "Prossima azione").</summary>
    IReadOnlyDictionary<Guid, Reminder>? NextReminderByContact = null,
    /// <summary>Ultima Activity CallFissata per contatto della pagina corrente (colonna "Prossima azione" — data della call).</summary>
    IReadOnlyDictionary<Guid, Activity>? NextCallByContact = null,
    /// <summary>Azienda per contatto della pagina corrente — solo per gli Id restituiti in Items, non l'intera tabella.</summary>
    IReadOnlyDictionary<Guid, Azienda>? AziendaByContact = null);
