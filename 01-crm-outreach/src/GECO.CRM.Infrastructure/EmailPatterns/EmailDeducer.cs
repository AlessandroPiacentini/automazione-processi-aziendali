using GECO.CRM.Domain.EmailPatterns;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;

namespace GECO.CRM.Infrastructure.EmailPatterns;

/// <summary>
/// Se il pattern del dominio non è noto con abbastanza campioni,
/// **non deduce affatto** (restituisce null, lascia <see cref="EmailStatus.DaReperire"/>) invece di
/// indovinare: un indirizzo inventato rischia di tornare indietro come bounce.
/// </summary>
public class EmailDeducer(IDomainEmailPatternRepository patternRepository)
{
    public async Task<(string? Email, EmailStatus Status)> DeduceAsync(string fullName, string domain, CancellationToken cancellationToken = default)
    {
        var pattern = await patternRepository.GetByDomainAsync(domain, cancellationToken);
        if (pattern is null || pattern.Pattern == EmailPatternType.Sconosciuto || pattern.ConfirmedSamples < EmailPatternMatcher.MinAgreeingSamples)
        {
            return (null, EmailStatus.DaReperire);
        }

        var localPart = EmailPatternMatcher.Deduce(fullName, pattern.Pattern);
        if (string.IsNullOrEmpty(localPart))
        {
            return (null, EmailStatus.DaReperire);
        }

        return ($"{localPart}@{pattern.Domain}", EmailStatus.Probabile);
    }
}
