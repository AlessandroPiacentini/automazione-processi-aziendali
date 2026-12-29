using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Persistence;

namespace GECO.CRM.Infrastructure.Repositories;

/// <summary>
/// Predicati condivisi su <see cref="Contact"/> composti su un <see cref="CrmDbContext"/> per le
/// sottoquery su Activities/SendJobs — un solo punto per regole che devono restare identiche ovunque
/// vengano usate (es. il KPI "Da contattare" e la lista Contatti con lo stesso saved filter, che in
/// passato avevano definizioni divergenti).
/// </summary>
public static class ContactFilters
{
    /// <summary>
    /// "Da scrivere": email nota e presumibilmente valida (Verificata/Probabile — esclude
    /// DaReperire/Consegnata/Bounced/NonValida), nessuna EmailInviata mai registrata, nessun SendJob
    /// ancora InCoda (altrimenti un invio già pianificato risulterebbe "da scrivere" una seconda
    /// volta) e stage ancora lavorabile (esclude Risposto/CallFissata/NonInTarget/Vinto/Perso).
    /// </summary>
    public static IQueryable<Contact> WhereDaScrivere(this IQueryable<Contact> contacts, CrmDbContext dbContext) =>
        contacts.Where(c =>
            (c.EmailStatus == EmailStatus.Verificata || c.EmailStatus == EmailStatus.Probabile) &&
            !dbContext.Activities.Any(a => a.ContactId == c.Id && a.Type == ActivityType.EmailInviata) &&
            !dbContext.SendJobs.Any(j => j.ContactId == c.Id && j.Status == SendStatus.InCoda) &&
            c.Stage != Stage.Risposto && c.Stage != Stage.CallFissata && c.Stage != Stage.NonInTarget &&
            c.Stage != Stage.Vinto && c.Stage != Stage.Perso);
}
