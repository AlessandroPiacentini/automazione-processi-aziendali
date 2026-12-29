using GECO.CRM.Domain.Repositories;

namespace GECO.CRM.Web.Contracts;

public sealed record CampaignStatsDto(
    int TotalContacts,
    IReadOnlyDictionary<string, int> ByStage,
    IReadOnlyDictionary<string, int> ByEmailStatus,
    int EmailsSent,
    int Bounces,
    int Replies,
    IReadOnlyDictionary<string, int> BySource,
    int ContactsWithEmailNeverSent,
    IReadOnlyList<string> QuarantinedDomains)
{
    public static CampaignStatsDto FromDomain(CampaignStats stats) => new(
        stats.TotalContacts,
        stats.ByStage.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
        stats.ByEmailStatus.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
        stats.EmailsSent,
        stats.Bounces,
        stats.Replies,
        stats.BySource.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
        stats.ContactsWithEmailNeverSent,
        stats.QuarantinedDomains);
}
