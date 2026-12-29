using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;

namespace GECO.CRM.Infrastructure.Experiments;

/// <summary>Crea nuove MessageTemplateVersion (champion o challenger), applicando il vincolo "un solo challenger attivo per TemplateKey".</summary>
public class TemplateVersionService(IMessageTemplateVersionRepository repository, IUnitOfWork unitOfWork)
{
    public const string ChampionArm = "champion";

    public async Task<MessageTemplateVersion> CreateVersionAsync(
        string templateKey, string experimentArm, string subject, string htmlBody, string changeReason,
        Guid? verticalId = null, string? angleId = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(experimentArm);

        if (!string.Equals(experimentArm, ChampionArm, StringComparison.OrdinalIgnoreCase))
        {
            var existingChallenger = await repository.GetActiveChallengerAsync(templateKey, cancellationToken);
            if (existingChallenger is not null)
            {
                throw new InvalidOperationException(
                    $"Esiste già un challenger attivo ('{existingChallenger.ExperimentArm}', v{existingChallenger.Version}) per il template '{templateKey}'. " +
                    "Ritiralo (o promuovilo/declassalo) prima di proporne un altro — un solo challenger alla volta.");
            }
        }

        var existingVersions = await repository.GetVersionsForTemplateKeyAsync(templateKey, cancellationToken);
        var nextVersion = existingVersions.Count == 0 ? 1 : existingVersions.Max(v => v.Version) + 1;

        var version = MessageTemplateVersion.Create(verticalId, templateKey, nextVersion, experimentArm, subject, htmlBody, angleId, changeReason);
        await repository.AddAsync(version, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return version;
    }
}
