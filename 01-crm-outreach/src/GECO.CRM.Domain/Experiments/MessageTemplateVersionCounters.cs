using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Experiments;

/// <summary>
/// Ricalcolo puro dei contatori denormalizzati di MessageTemplateVersion dalle
/// Activity, stessa attribuzione "risposta → ultimo invio pertinente prima di essa" già usata da
/// AnalyticsService.GetAnalyticsAsync per il rendimento per template (qui scoperta per singolo
/// braccio invece che per TemplateKey aggregato). I contatori sono una cache di lettura: questo
/// metodo è la fonte di verità con cui verificarli, non un percorso alternativo di calcolo.
/// </summary>
public static class MessageTemplateVersionCounters
{
    public static (int Sends, int Replies, int PositiveReplies) Recalculate(Guid templateVersionId, IReadOnlyList<Activity> activities)
    {
        var byContact = activities.GroupBy(a => a.ContactId);
        int sends = 0, replies = 0, positive = 0;

        foreach (var contactActivities in byContact)
        {
            var sendActs = contactActivities
                .Where(a => a.Type == ActivityType.EmailInviata && a.MessageTemplateVersionId == templateVersionId)
                .OrderBy(a => a.Timestamp)
                .ToList();
            if (sendActs.Count == 0)
            {
                continue;
            }
            sends += sendActs.Count;

            var firstSendAt = sendActs[0].Timestamp;
            var repliesAfter = contactActivities
                .Where(a => a.Type == ActivityType.EmailRisposta && a.Timestamp >= firstSendAt)
                .ToList();
            if (repliesAfter.Count > 0)
            {
                replies++;
                if (repliesAfter.Any(a => a.Outcome == ActivityOutcome.Positiva))
                {
                    positive++;
                }
            }
        }

        return (sends, replies, positive);
    }
}
