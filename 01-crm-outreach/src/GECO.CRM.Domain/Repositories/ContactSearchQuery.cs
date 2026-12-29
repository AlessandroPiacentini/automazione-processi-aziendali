using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Repositories;

public sealed record ContactSearchQuery(
    Stage? Stage = null,
    string? Segment = null,
    EmailStatus? EmailStatus = null,
    string? SearchText = null,
    int Page = 1,
    int PageSize = 25,
    LinkedInStatus? LinkedInStatus = null,
    ContactSource? Source = null,
    string? Owner = null,
    /// <summary>Filtro rapido "Senza email" — Email nullo/vuoto.</summary>
    bool WithoutEmail = false,
    /// <summary>Filtro rapido "Ha promemoria" — almeno un Reminder Aperto.</summary>
    bool HasOpenReminder = false,
    /// <summary>Colonna di ordinamento richiesta dall'utente (DataTable) — null = ordine di priorità operativa di default.</summary>
    string? SortKey = null,
    bool SortDescending = false,
    SavedContactFilter SavedFilter = SavedContactFilter.None,
    /// <summary>Filtro rapido "Con email, mai contattati" — Email presente, nessuna Activity EmailInviata mai registrata per il contatto.</summary>
    bool HasEmailNeverSent = false,
    /// <summary>Filtro per verticale — selettore globale della UI, "Tutti" = null.</summary>
    Guid? VerticalId = null,
    Guid? AziendaId = null);
