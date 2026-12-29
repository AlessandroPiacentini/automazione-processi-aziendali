namespace GECO.CRM.Infrastructure.Seeding;

public sealed record TemplateVersionBackfillResult(int VersionsCreated, IReadOnlyList<string> Log);
