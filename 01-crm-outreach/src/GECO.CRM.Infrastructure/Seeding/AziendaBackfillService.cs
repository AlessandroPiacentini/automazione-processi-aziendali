using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Normalization;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GECO.CRM.Infrastructure.Seeding;

/// <summary>
/// Backfill una-tantum idempotente in due passi:
/// (1) assegna ogni Contact senza VerticalId al verticale 'cqs'; (2) collega ogni
/// Contact con Company non vuota a un'Azienda (trovata per NameNormalized o creata) e ne deduce
/// EmailDomain solo da email confermate (Verificata/Consegnata), mai da domini generici. Rieseguibile
/// senza effetto: agisce solo su Contact ancora senza VerticalId/AziendaId.
/// </summary>
public class AziendaBackfillService(CrmDbContext dbContext, ILogger<AziendaBackfillService> logger)
{
    public async Task<AziendaBackfillResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var log = new List<string>();

        var cqs = await dbContext.Verticals.FirstOrDefaultAsync(v => v.Key == "cqs", cancellationToken)
            ?? throw new InvalidOperationException("Il verticale 'cqs' non esiste: eseguire prima --seed-verticals.");

        var contactsWithoutVertical = await dbContext.Contacts
            .Where(c => c.VerticalId == null)
            .ToListAsync(cancellationToken);

        foreach (var contact in contactsWithoutVertical)
        {
            contact.AssignToVertical(cqs.Id);
        }
        if (contactsWithoutVertical.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var verticalLine = $"Verticale: {contactsWithoutVertical.Count} contatti assegnati a 'cqs'.";
        log.Add(verticalLine);
        logger.LogInformation("Backfill aziende — {Line}", verticalLine);

        var contactsNeedingAzienda = await dbContext.Contacts
            .Where(c => c.AziendaId == null && c.Company != null && c.Company != string.Empty)
            .ToListAsync(cancellationToken);

        var aziendeCreated = 0;
        var contactsLinked = 0;
        // Le aziende create in questo stesso giro non sono ancora salvate (un solo SaveChanges a fine
        // ciclo, per non fare un round-trip per riga): FirstOrDefaultAsync interroga solo il DB e non
        // le vedrebbe, producendo un duplicato per il secondo contatto della stessa azienda. Questa
        // cache locale è il fix.
        var createdThisRun = new Dictionary<(Guid VerticalId, string NameNormalized), Azienda>();

        foreach (var contact in contactsNeedingAzienda)
        {
            var verticalId = contact.VerticalId ?? cqs.Id;
            var nameNormalized = CompanyNameNormalizer.Normalize(contact.Company);
            if (string.IsNullOrWhiteSpace(nameNormalized))
            {
                continue;
            }

            var key = (verticalId, nameNormalized);
            if (!createdThisRun.TryGetValue(key, out var azienda))
            {
                azienda = await dbContext.Aziende
                    .FirstOrDefaultAsync(a => a.VerticalId == verticalId && a.NameNormalized == nameNormalized, cancellationToken);
            }

            if (azienda is null)
            {
                azienda = Azienda.Create(verticalId, contact.Company!, sourceName: "backfill-contatti-esistenti");
                await dbContext.Aziende.AddAsync(azienda, cancellationToken);
                createdThisRun[key] = azienda;
                aziendeCreated++;

                var createdLine = $"Azienda creata: '{azienda.Name}'.";
                log.Add(createdLine);
                logger.LogInformation("Backfill aziende — {Line}", createdLine);
            }

            contact.AssignToAzienda(azienda.Id, azienda.Name);
            contactsLinked++;

            var domain = ExtractConfirmedEmailDomain(contact);
            if (domain is not null && azienda.EmailDomain is null)
            {
                azienda.SetEmailDomain(domain);
            }

            var linkLine = $"Contatto {contact.Id} ('{contact.FullName}') collegato a '{azienda.Name}'.";
            log.Add(linkLine);
            logger.LogInformation("Backfill aziende — {Line}", linkLine);
        }

        if (contactsNeedingAzienda.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return new AziendaBackfillResult(contactsWithoutVertical.Count, aziendeCreated, contactsLinked, log);
    }

    /// <summary>Mai da un'email Probabile/DaReperire (dedotta, non confermata) né da un dominio generico — sarebbe un cap per dominio inventato.</summary>
    private static string? ExtractConfirmedEmailDomain(Contact contact)
    {
        if (contact.EmailStatus != EmailStatus.Verificata && contact.EmailStatus != EmailStatus.Consegnata)
        {
            return null;
        }
        if (string.IsNullOrWhiteSpace(contact.Email))
        {
            return null;
        }

        var at = contact.Email.IndexOf('@');
        if (at < 0 || at == contact.Email.Length - 1)
        {
            return null;
        }

        var domain = contact.Email[(at + 1)..].Trim().ToLowerInvariant();
        return GenericEmailDomains.IsGeneric(domain) ? null : domain;
    }
}
