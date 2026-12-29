using GECO.CRM.Domain.EmailPatterns;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.EmailPatterns;

/// <summary>
/// Wrapper sottile sulla logica pura di <see cref="EmailPatternMatcher"/>: raggruppa le email
/// confermate (Verificata/Consegnata) per dominio, rileva il pattern per ogni campione, ne calcola il
/// consenso e persiste. Nessuna logica di matching qui — solo query e upsert.
/// </summary>
public class EmailPatternLearner(CrmDbContext dbContext, IDomainEmailPatternRepository patternRepository, IUnitOfWork unitOfWork)
{
    public async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        var confirmed = await dbContext.Contacts
            .Where(c => c.Email != null && (c.EmailStatus == EmailStatus.Verificata || c.EmailStatus == EmailStatus.Consegnata))
            .Select(c => new { c.FullName, c.Email })
            .ToListAsync(cancellationToken);

        var byDomain = confirmed
            .Select(c => new { c.FullName, Domain = ExtractDomain(c.Email!) })
            .Where(x => x.Domain is not null)
            .GroupBy(x => x.Domain!, StringComparer.OrdinalIgnoreCase);

        var domainsUpdated = 0;
        foreach (var group in byDomain)
        {
            var localParts = confirmed
                .Where(c => string.Equals(ExtractDomain(c.Email!), group.Key, StringComparison.OrdinalIgnoreCase))
                .Select(c => (c.FullName, LocalPart: ExtractLocalPart(c.Email!)));

            var detected = localParts
                .Select(x => EmailPatternMatcher.Detect(x.FullName, x.LocalPart))
                .Where(p => p is not null)
                .Select(p => p!.Value)
                .ToList();

            var (pattern, confidence) = EmailPatternMatcher.DetermineConsensus(detected);

            var existing = await patternRepository.GetByDomainAsync(group.Key, cancellationToken);
            if (existing is null)
            {
                await patternRepository.AddAsync(DomainEmailPattern.Create(group.Key, pattern, detected.Count, confidence), cancellationToken);
            }
            else
            {
                existing.Update(pattern, detected.Count, confidence);
            }

            domainsUpdated++;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return domainsUpdated;
    }

    private static string? ExtractDomain(string email)
    {
        var atIndex = email.LastIndexOf('@');
        return atIndex < 0 || atIndex == email.Length - 1 ? null : email[(atIndex + 1)..].ToLowerInvariant();
    }

    private static string ExtractLocalPart(string email)
    {
        var atIndex = email.LastIndexOf('@');
        return atIndex < 0 ? email : email[..atIndex];
    }
}
