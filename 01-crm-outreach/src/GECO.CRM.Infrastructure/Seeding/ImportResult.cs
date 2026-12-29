namespace GECO.CRM.Infrastructure.Seeding;

public sealed record ImportResult(
    int ContactsCreated,
    int ContactsUpdated,
    int ContactsSkipped,
    int ActivitiesInserted,
    int ActivitiesSkippedDuplicate,
    int SentLogRowsProcessed,
    int SentLogRowsSkippedNoMatch,
    int SentLogRowsSkippedNotSent,
    IReadOnlyList<string> Warnings);
