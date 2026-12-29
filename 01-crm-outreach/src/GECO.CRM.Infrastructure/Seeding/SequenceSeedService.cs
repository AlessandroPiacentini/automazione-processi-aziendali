using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using Microsoft.Extensions.Logging;

namespace GECO.CRM.Infrastructure.Seeding;

/// <summary>
/// Seed una-tantum idempotente della sequenza CQS: ricostruisce la cadenza reale già
/// in uso a mano — passo 1 il giorno stesso, due follow-up NoReply a +4 e +11 giorni. Rieseguibile
/// senza effetto: se una sequenza "cqs-standard" esiste già, non tocca niente.
/// </summary>
public class SequenceSeedService(IVerticalRepository verticalRepository, ISequenceRepository sequenceRepository, IUnitOfWork unitOfWork, ILogger<SequenceSeedService> logger)
{
    private const string SequenceKey = "cqs-standard";

    /// <summary>
    /// Deviazione dichiarata: solo il passo 1 (`cqs-vertici`) ha un `EmailTemplate` reale già esistente
    /// (mappatura legacy in `OutreachMigrationService`) — i due follow-up sono contenuto nuovo, mai
    /// scritto prima, quindi qui si semina solo la struttura/temporizzazione della sequenza (le chiavi
    /// dei template, non il loro testo): un `SendJob` generato per questi passi fallirà con "Template
    /// non trovato" (comportamento esistente, non distruttivo) finché non verranno creati davvero i due
    /// `EmailTemplate` corrispondenti — scrivere quel copy è una decisione di contenuto, non qualcosa da
    /// inventare qui.
    /// </summary>
    public async Task<SequenceSeedResult> SeedCqsStandardAsync(CancellationToken cancellationToken = default)
    {
        var existing = await sequenceRepository.GetByKeyAsync(SequenceKey, cancellationToken);
        if (existing is not null)
        {
            logger.LogInformation("Seed sequenze: '{Key}' esiste già ({SequenceId}), nessuna modifica.", SequenceKey, existing.Id);
            return new SequenceSeedResult(existing.Id, Created: false);
        }

        var cqs = await verticalRepository.GetByKeyAsync("cqs", cancellationToken)
            ?? throw new InvalidOperationException("Il verticale 'cqs' non esiste ancora — eseguire prima --seed-verticals.");

        var sequence = Sequence.Create(cqs.Id, SequenceKey, "CQS — cadenza standard (3 tocchi)");
        sequence.AddStep(1, delayDays: 0, templateKey: "cqs-vertici", channel: SequenceChannel.Email, condition: StepCondition.Sempre);
        sequence.AddStep(2, delayDays: 4, templateKey: "cqs-follow-up-4gg", channel: SequenceChannel.Email, condition: StepCondition.NoReply);
        sequence.AddStep(3, delayDays: 11, templateKey: "cqs-follow-up-11gg-chiusura", channel: SequenceChannel.Email, condition: StepCondition.NoReply);
        sequence.Activate();

        await sequenceRepository.AddAsync(sequence, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Seed sequenze: creata '{Key}' ({SequenceId}) con 3 passi.", SequenceKey, sequence.Id);
        return new SequenceSeedResult(sequence.Id, Created: true);
    }
}

public record SequenceSeedResult(Guid SequenceId, bool Created);
