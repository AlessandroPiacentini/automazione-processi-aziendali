namespace GECO.CRM.Infrastructure.Seeding;

public sealed record ActivityBackfillResult(int TemplateKeysBackfilled, int OutcomesBackfilled, IReadOnlyList<string> Assignments);
