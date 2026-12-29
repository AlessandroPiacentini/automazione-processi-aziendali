using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Guardrails;

namespace GECO.CRM.Infrastructure.Sequences;

public sealed record SequenceEngineResult(int Stopped, int Advanced, int Rescheduled, int Completed, int Skipped);

/// <summary>
/// Un giro consuma le iscrizioni dovute (<see cref="ISequenceRepository.GetDueEnrollmentsAsync"/>),
/// valuta le condizioni di stop **in codice** (mai nel prompt), poi la condizione del passo, poi i
/// guard-rail, prima di accodare un invio o creare un promemoria LinkedIn. Nessuna dipendenza da
/// <c>IConfiguration</c>/opzioni propria: <see cref="GuardrailThresholds"/> è costruito dal chiamante
/// (<c>SequenceEngineWorker</c>, nel Worker), stessa filosofia di <see cref="GuardrailEvaluator"/>.
/// </summary>
public class SequenceEngineService(
    ISequenceRepository sequenceRepository,
    IContactRepository contactRepository,
    IGuardrailService guardrailService,
    GuardrailEvaluator guardrailEvaluator,
    ISendJobQueue sendJobQueue,
    IReminderRepository reminderRepository,
    IUnitOfWork unitOfWork)
{
    /// <summary>Elenco canonico, identico a G16 e ripetuto qui.</summary>
    private static readonly Stage[] ExclusionStages = [Stage.CallFissata, Stage.Vinto, Stage.Perso, Stage.NonInTarget];

    private const int MaxEnrollmentsPerTick = 100;

    public async Task<SequenceEngineResult> RunAsync(DateTime utcNow, GuardrailThresholds thresholds, CancellationToken cancellationToken = default)
    {
        var dueEnrollments = await sequenceRepository.GetDueEnrollmentsAsync(utcNow, MaxEnrollmentsPerTick, cancellationToken);

        int stopped = 0, advanced = 0, rescheduled = 0, completed = 0, skipped = 0;

        foreach (var enrollment in dueEnrollments)
        {
            var contact = await contactRepository.GetByIdAsync(enrollment.ContactId, includeActivities: true, cancellationToken);
            if (contact is null)
            {
                skipped++;
                continue;
            }

            // Kill switch: mai chiudere l'iscrizione per un blocco temporaneo di sistema, si riprova al
            // prossimo giro senza toccare nulla. Il kill switch si comporta così ovunque nel
            // sistema: mai una chiusura permanente, sempre "riprova".
            if (!await guardrailService.IsSendingEnabledAsync(contact.VerticalId, cancellationToken))
            {
                skipped++;
                continue;
            }

            // Condizioni di stop (2a), in ordine — la prima che si applica vince, nessuna combinazione.
            var repliedByHuman = contact.Activities.Any(a =>
                (a.Type == ActivityType.EmailRisposta || a.Type == ActivityType.DmRisposta) &&
                a.Timestamp > enrollment.EnrolledAt && !a.IsAutoReply);
            if (repliedByHuman)
            {
                enrollment.Stop("Risposto");
                stopped++;
                await unitOfWork.SaveChangesAsync(cancellationToken);
                continue;
            }

            if (contact.Unsubscribed)
            {
                enrollment.Stop("Unsubscribed");
                stopped++;
                await unitOfWork.SaveChangesAsync(cancellationToken);
                continue;
            }

            // Solo l'hard bounce marca EmailStatus.Bounced (il soft è solo tracciato)
            // — nessuna query separata sulle Activity necessaria, lo stato del contatto
            // è già la fonte di verità per questa distinzione in tutto il resto del sistema.
            if (contact.EmailStatus == EmailStatus.Bounced)
            {
                enrollment.Stop("Bounced");
                stopped++;
                await unitOfWork.SaveChangesAsync(cancellationToken);
                continue;
            }

            if (ExclusionStages.Contains(contact.Stage))
            {
                enrollment.Stop($"Stage:{contact.Stage}");
                stopped++;
                await unitOfWork.SaveChangesAsync(cancellationToken);
                continue;
            }

            var sequence = await sequenceRepository.GetByIdAsync(enrollment.SequenceId, cancellationToken);
            if (sequence is null)
            {
                enrollment.Stop("SequenzaEliminata");
                stopped++;
                await unitOfWork.SaveChangesAsync(cancellationToken);
                continue;
            }

            var nextStepOrder = enrollment.CurrentStep + 1;
            var step = sequence.Steps.SingleOrDefault(s => s.Order == nextStepOrder);
            if (step is null)
            {
                enrollment.Complete();
                completed++;
                await unitOfWork.SaveChangesAsync(cancellationToken);
                continue;
            }

            // Condizione del passo (2b): per NoReply la mancata risposta è già garantita da 2a — se
            // avesse risposto un umano saremmo già usciti con Stop("Risposto"). Sempre non ha
            // condizioni. Nessun controllo aggiuntivo qui per costruzione, non per omissione.

            if (step.Channel == SequenceChannel.LinkedInManuale)
            {
                var reminderText = $"Follow-up LinkedIn (sequenza '{sequence.Name}', passo {step.Order}) per {contact.FullName} — {contact.Company}. Template di riferimento: {step.TemplateKey}.";
                await reminderRepository.AddAsync(Reminder.Create(contact.Id, utcNow, reminderText, "Worker:SequenceEngine"), cancellationToken);
                AdvanceOrComplete(enrollment, sequence, step);
                advanced++;
                await unitOfWork.SaveChangesAsync(cancellationToken);
                continue;
            }

            // Guard-rail (2c) — un blocco qui riprogramma, non ferma né salta il passo. Solo un
            // verdetto Terminal (G7, EmailStatus irrecuperabile) chiude l'iscrizione: non cambierà da
            // solo al prossimo giro, riprogrammarla all'infinito non avrebbe senso.
            var verdict = await guardrailEvaluator.EvaluateAsync(contact, thresholds, utcNow, cancellationToken);
            if (!verdict.Allowed)
            {
                if (verdict.Terminal)
                {
                    enrollment.Stop(verdict.BlockedBy ?? "EmailNonRecuperabile");
                    stopped++;
                }
                else
                {
                    enrollment.Reschedule(verdict.RetryAfter ?? utcNow.AddHours(1));
                    rescheduled++;
                }
                await unitOfWork.SaveChangesAsync(cancellationToken);
                continue;
            }

            // Passo Email (2d): IdempotencyKey su enrollment+step (non contact+data come
            // outreach_queue_send) — più passi della stessa sequenza sullo stesso contatto in giorni
            // diversi sono per definizione invii distinti, mai duplicati per costruzione.
            var job = SendJob.Create(
                contact.Id, step.TemplateKey, utcNow, decisionId: null,
                idempotencyKey: $"seq:{enrollment.Id}:{step.Order}", enrollmentId: enrollment.Id, sequenceStepOrder: step.Order);
            await sendJobQueue.EnqueueIdempotentAsync(job, cancellationToken);

            AdvanceOrComplete(enrollment, sequence, step);
            advanced++;
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return new SequenceEngineResult(stopped, advanced, rescheduled, completed, skipped);
    }

    /// <summary>Se non c'è un passo successivo, la sequenza è finita: consuma comunque il passo appena elaborato (CurrentStep coerente) prima di completare.</summary>
    private static void AdvanceOrComplete(SequenceEnrollment enrollment, Sequence sequence, SequenceStep stepJustProcessed)
    {
        var followingStep = sequence.Steps.SingleOrDefault(s => s.Order == stepJustProcessed.Order + 1);
        if (followingStep is null)
        {
            enrollment.AdvanceToNextStep(0);
            enrollment.Complete();
        }
        else
        {
            enrollment.AdvanceToNextStep(followingStep.DelayDays);
        }
    }
}
