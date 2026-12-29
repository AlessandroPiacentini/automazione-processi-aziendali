using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Domain.Validation;
using Microsoft.Extensions.Logging;

namespace GECO.CRM.Infrastructure.Seeding;

/// <summary>Seed una-tantum idempotente della voce nota di blacklist — la stessa formulazione già registrata come obiezione nel playbook "cqs", qui promossa a voce di blacklist globale vera e propria, controllata a runtime.</summary>
public class ForbiddenPhraseSeedService(IForbiddenPhraseRepository repository, IUnitOfWork unitOfWork, ILogger<ForbiddenPhraseSeedService> logger)
{
    private const string KnownPhrase = "è ancora manuale o l'avete già automatizzata?";
    private const string KnownReason = "invita alla chiusura della conversazione; formulazione a risposta binaria con esito negativo probabile";

    public async Task<ForbiddenPhraseSeedResult> SeedKnownPhraseAsync(CancellationToken cancellationToken = default)
    {
        var existing = await repository.ListAsync(verticalId: null, cancellationToken);
        var normalizedKnown = PhraseChecker.Normalize(KnownPhrase);
        var alreadySeeded = existing.FirstOrDefault(p => PhraseChecker.Normalize(p.Phrase) == normalizedKnown);
        if (alreadySeeded is not null)
        {
            logger.LogInformation("Seed blacklist: voce nota già presente ({Id}), nessuna modifica.", alreadySeeded.Id);
            return new ForbiddenPhraseSeedResult(alreadySeeded.Id, Created: false);
        }

        var phrase = ForbiddenPhrase.Create(KnownPhrase, KnownReason, addedBy: "Analyst");
        await repository.AddAsync(phrase, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Seed blacklist: creata la voce nota ({Id}).", phrase.Id);
        return new ForbiddenPhraseSeedResult(phrase.Id, Created: true);
    }
}

public record ForbiddenPhraseSeedResult(Guid PhraseId, bool Created);
