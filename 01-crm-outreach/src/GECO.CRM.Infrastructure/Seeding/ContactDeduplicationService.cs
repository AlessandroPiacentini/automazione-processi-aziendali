using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Normalization;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GECO.CRM.Infrastructure.Seeding;

/// <summary>
/// Deduplica una-tantum (ri-eseguibile senza effetto se non restano
/// duplicati) dei contatti già in DB: due righe sono duplicate se condividono la stessa email
/// *reale* (case-insensitive — un segnaposto come "da verificare" non conta mai, vedi
/// <see cref="LooksLikeRealEmail"/>: incidente reale in produzione, due persone diverse fuse perché
/// condividevano quel testo letterale nel campo Email) OPPURE lo stesso fullName+company normalizzati
/// *con company non vuota* (un nome comune senza azienda non basta da solo — troppo debole come
/// segnale) — unite per transitività (union-find) così una riga con email ma senza company
/// coincidente a un'altra riga con lo stesso nome ma email mancante vengono comunque riconosciute
/// come lo stesso contatto. Tra i duplicati sopravvive quello con la mail di qualità migliore
/// (Verificata/Consegnata > Probabile > DaReperire > Bounced/NonValida — "tenere il record con mail
/// reale/personale"); le sue Activity/Reminder/SendJob/InboundMessage vengono riassegnate al
/// sopravvissuto prima di rimuovere i duplicati.
///
/// <see cref="FindDuplicateGroupsAsync"/> espone la sola fase di ricerca (nessuna mutazione) per il
/// tool MCP outreach_find_duplicates — una preview da rivedere prima di un merge, dato l'incidente di
/// produzione sopra: mai fondere automaticamente senza revisione umana di ogni gruppo.
/// <see cref="MergeAsync"/> espone la fusione esplicita di una singola coppia (outreach_merge_contacts),
/// stessa logica di riassegnazione di <see cref="RunAsync"/> ma su una coppia scelta dal chiamante,
/// mai indovinata.
/// </summary>
public class ContactDeduplicationService(CrmDbContext dbContext, ILogger<ContactDeduplicationService> logger)
{
    public async Task<ContactDeduplicationResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var duplicateGroups = await BuildDuplicateGroupsAsync(cancellationToken);

        var mergeLog = new List<string>();
        var removed = 0;

        foreach (var group in duplicateGroups)
        {
            var ordered = group.OrderByDescending(QualityRank).ThenBy(c => c.CreatedAt).ToList();
            var winner = ordered[0];
            var losers = ordered.Skip(1).ToList();

            foreach (var loser in losers)
            {
                // Bulk ExecuteUpdate/ExecuteDelete di proposito, non Remove()+SaveChanges(): loser è già
                // tracciato (caricato a inizio metodo) con la sua Activities collection in memoria — un
                // Remove() qui farebbe scattare il cascade-delete lato client di EF su quella collezione
                // stale, cancellando le Activity appena riassegnate invece di lasciarle sul sopravvissuto.
                await ReassignAsync(loser.Id, winner.Id, cancellationToken);
                await dbContext.Contacts.Where(c => c.Id == loser.Id).ExecuteDeleteAsync(cancellationToken);

                var line = $"'{loser.FullName}' ({loser.Company}, {loser.EmailStatus}, id={loser.Id}) unito in '{winner.FullName}' ({winner.Company}, {winner.EmailStatus}, id={winner.Id})";
                mergeLog.Add(line);
                logger.LogInformation("Deduplica contatti — {Line}", line);
                removed++;
            }
        }

        return new ContactDeduplicationResult(duplicateGroups.Count, removed, mergeLog);
    }

    /// <summary>Sola ricerca, nessuna mutazione — per la preview MCP (outreach_find_duplicates).</summary>
    public async Task<IReadOnlyList<DuplicateGroup>> FindDuplicateGroupsAsync(CancellationToken cancellationToken = default)
    {
        var duplicateGroups = await BuildDuplicateGroupsAsync(cancellationToken);
        return duplicateGroups
            .Select(g =>
            {
                var winner = g.OrderByDescending(QualityRank).ThenBy(c => c.CreatedAt).First();
                return new DuplicateGroup(g, winner.Id);
            })
            .ToList();
    }

    /// <summary>Fonde esplicitamente una coppia già scelta dal chiamante (outreach_merge_contacts) — mai un match automatico indovinato.</summary>
    public async Task<ContactMergeResult> MergeAsync(Guid keepId, Guid mergeId, CancellationToken cancellationToken = default)
    {
        if (keepId == mergeId)
        {
            throw new InvalidOperationException("keepId e mergeId non possono coincidere.");
        }

        var keep = await dbContext.Contacts.AsNoTracking().FirstOrDefaultAsync(c => c.Id == keepId, cancellationToken)
            ?? throw new InvalidOperationException($"Contatto da tenere {keepId} non trovato.");
        var merge = await dbContext.Contacts.AsNoTracking().FirstOrDefaultAsync(c => c.Id == mergeId, cancellationToken)
            ?? throw new InvalidOperationException($"Contatto da unire {mergeId} non trovato.");

        await ReassignAsync(merge.Id, keep.Id, cancellationToken);
        await dbContext.Contacts.Where(c => c.Id == merge.Id).ExecuteDeleteAsync(cancellationToken);

        var line = $"'{merge.FullName}' ({merge.Company}, id={merge.Id}) unito manualmente in '{keep.FullName}' ({keep.Company}, id={keep.Id})";
        logger.LogInformation("Merge contatti (manuale, MCP) — {Line}", line);

        return new ContactMergeResult(keep.Id, merge.Id, merge.FullName, merge.Company);
    }

    private async Task<List<List<Contact>>> BuildDuplicateGroupsAsync(CancellationToken cancellationToken)
    {
        var contacts = await dbContext.Contacts.AsNoTracking().ToListAsync(cancellationToken);
        var parent = contacts.ToDictionary(c => c.Id, c => c.Id);

        Guid Find(Guid x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }

        void Union(Guid a, Guid b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb)
            {
                parent[ra] = rb;
            }
        }

        foreach (var group in contacts
            .Where(c => !string.IsNullOrWhiteSpace(c.Company))
            .GroupBy(c => $"{Normalize(c.FullName)}|{CompanyNameNormalizer.Normalize(c.Company)}")
            .Where(g => g.Count() > 1))
        {
            foreach (var c in group.Skip(1))
            {
                Union(group.First().Id, c.Id);
            }
        }

        foreach (var group in contacts
            .Where(c => LooksLikeRealEmail(c.Email))
            .GroupBy(c => c.Email!.Trim().ToLowerInvariant())
            .Where(g => g.Count() > 1))
        {
            foreach (var c in group.Skip(1))
            {
                Union(group.First().Id, c.Id);
            }
        }

        return contacts.GroupBy(c => Find(c.Id)).Where(g => g.Count() > 1).Select(g => g.ToList()).ToList();
    }

    private async Task ReassignAsync(Guid fromContactId, Guid toContactId, CancellationToken cancellationToken)
    {
        await dbContext.Activities.Where(a => a.ContactId == fromContactId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ContactId, toContactId), cancellationToken);
        await dbContext.Reminders.Where(r => r.ContactId == fromContactId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ContactId, toContactId), cancellationToken);
        await dbContext.SendJobs.Where(j => j.ContactId == fromContactId)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.ContactId, toContactId), cancellationToken);
        await dbContext.InboundMessages.Where(m => m.ContactId == fromContactId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.ContactId, toContactId), cancellationToken);
    }

    private static string Normalize(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>
    /// Controllo minimale ma sufficiente a escludere segnaposto come "da verificare" (visti nel seed
    /// reale) dal segnale di dedup per email: deve avere una '@' con del testo prima e dopo, un '.'
    /// nel dominio, e nessuno spazio.
    /// </summary>
    private static bool LooksLikeRealEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Contains(' '))
        {
            return false;
        }

        var trimmed = email.Trim();
        var at = trimmed.IndexOf('@');
        if (at <= 0 || at == trimmed.Length - 1)
        {
            return false;
        }

        var domain = trimmed[(at + 1)..];
        return domain.Contains('.');
    }

    /// <summary>Più alto = mail più affidabile — "tenere il record con mail reale/personale".</summary>
    private static int QualityRank(Contact c) => c.EmailStatus switch
    {
        EmailStatus.Verificata => 4,
        EmailStatus.Consegnata => 3,
        EmailStatus.Probabile => 2,
        EmailStatus.DaReperire => 1,
        _ => 0
    };
}

public sealed record DuplicateGroup(IReadOnlyList<Contact> Contacts, Guid SuggestedWinnerId);

public sealed record ContactMergeResult(Guid KeptId, Guid RemovedId, string RemovedFullName, string? RemovedCompany);
