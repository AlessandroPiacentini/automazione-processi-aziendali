namespace GECO.CRM.Infrastructure.Seeding;

public sealed record AziendaBackfillResult(
    int ContactsAssignedToVertical,
    int AziendeCreated,
    int ContactsLinkedToAzienda,
    IReadOnlyList<string> Log);
