using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Repositories;

public sealed record CampaignStats(
    int TotalContacts,
    IReadOnlyDictionary<Stage, int> ByStage,
    IReadOnlyDictionary<EmailStatus, int> ByEmailStatus,
    int EmailsSent,
    int Bounces,
    int Replies,
    IReadOnlyDictionary<ContactSource, int> BySource,
    /// <summary>Contatti "Da scrivere": stessa regola di SavedContactFilter.DaScrivere (ContactFilters.WhereDaScrivere) — email valida (Verificata/Probabile), nessuna EmailInviata, nessun SendJob InCoda, stage ancora lavorabile.</summary>
    int ContactsWithEmailNeverSent,
    /// <summary>Domini con più di 2 bounce hard negli ultimi 90 giorni (G15) — stessa soglia di GuardrailEvaluator.GetQuarantinedDomainsAsync, non un flag denormalizzato.</summary>
    IReadOnlyList<string> QuarantinedDomains);
