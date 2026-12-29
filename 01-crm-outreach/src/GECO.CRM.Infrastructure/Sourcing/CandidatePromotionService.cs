using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Normalization;
using GECO.CRM.Domain.Repositories;

namespace GECO.CRM.Infrastructure.Sourcing;

public sealed record CandidatePromotionResult(Azienda Azienda, bool WasDuplicate);

/// <summary>
/// "PromoteToAzienda(): crea l'Azienda, collega, marca Promosso. Se esiste già
/// un'azienda con lo stesso NameNormalized nel verticale → marca Duplicato e punta a quella esistente."
/// Logica applicativa (interroga il repository Azienda per il dedup), non un metodo di dominio puro —
/// per questo è un servizio a sé, non su <see cref="SourceCandidate"/> stesso.
/// </summary>
public class CandidatePromotionService(IAziendaRepository aziendaRepository, IUnitOfWork unitOfWork)
{
    public async Task<CandidatePromotionResult> PromoteAsync(SourceCandidate candidate, CancellationToken cancellationToken = default)
    {
        var nameNormalized = CompanyNameNormalizer.Normalize(candidate.RawName);
        var existing = await aziendaRepository.FindByNormalizedNameAsync(candidate.VerticalId, nameNormalized, cancellationToken);

        if (existing is not null)
        {
            candidate.MarkDuplicate(existing.Id);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return new CandidatePromotionResult(existing, WasDuplicate: true);
        }

        var azienda = Azienda.Create(candidate.VerticalId, candidate.RawName, candidate.SourceName, candidate.SourceUrl, partitaIva: candidate.PartitaIva);
        if (candidate.EmailDomain is not null)
        {
            azienda.SetEmailDomain(candidate.EmailDomain);
        }
        await aziendaRepository.AddAsync(azienda, cancellationToken);

        candidate.MarkPromoted(azienda.Id);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new CandidatePromotionResult(azienda, WasDuplicate: false);
    }
}
