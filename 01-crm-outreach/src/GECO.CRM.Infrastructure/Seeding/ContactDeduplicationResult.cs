namespace GECO.CRM.Infrastructure.Seeding;

public sealed record ContactDeduplicationResult(int GroupsMerged, int ContactsRemoved, IReadOnlyList<string> MergeLog);
