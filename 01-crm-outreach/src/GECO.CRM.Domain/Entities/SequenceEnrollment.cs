using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Un contatto iscritto a una <see cref="Sequence"/>. Al più una attiva per
/// <see cref="ContactId"/> — vincolo applicato con un indice univoco filtrato (<c>WHERE Status = 'Attiva'</c>),
/// non solo qui: un contatto in due sequenze contemporaneamente è il modo garantito per mandargli due
/// email lo stesso giorno.
/// </summary>
public class SequenceEnrollment
{
    public Guid Id { get; private set; }
    public Guid ContactId { get; private set; }
    public Guid SequenceId { get; private set; }
    public int CurrentStep { get; private set; }
    public DateTime? NextStepDueAt { get; private set; }
    public EnrollmentStatus Status { get; private set; } = EnrollmentStatus.Attiva;
    public string? StopReason { get; private set; }
    public DateTime EnrolledAt { get; private set; }

    private SequenceEnrollment()
    {
    }

    /// <summary>
    /// <paramref name="currentStep"/> parte da 0 (iscrizione esplicita, nessun passo ancora consumato) o
    /// da 1 (iscrizione automatica alla Contattato — il primo passo è già stato l'email che ha portato
    /// il contatto a quello stage).
    /// </summary>
    public static SequenceEnrollment Create(Guid contactId, Guid sequenceId, int currentStep, DateTime? nextStepDueAt)
    {
        if (currentStep < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(currentStep), "CurrentStep non può essere negativo.");
        }

        return new SequenceEnrollment
        {
            Id = Guid.NewGuid(),
            ContactId = contactId,
            SequenceId = sequenceId,
            CurrentStep = currentStep,
            NextStepDueAt = nextStepDueAt,
            Status = EnrollmentStatus.Attiva,
            EnrolledAt = DateTime.UtcNow
        };
    }

    public void AdvanceToNextStep(int delayDays)
    {
        if (Status != EnrollmentStatus.Attiva)
        {
            throw new InvalidOperationException($"L'iscrizione è in stato {Status}: non può avanzare.");
        }
        if (delayDays < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(delayDays), "Il delay non può essere negativo.");
        }

        CurrentStep++;
        NextStepDueAt = DateTime.UtcNow.AddDays(delayDays);
    }

    /// <summary>Idempotente apposta: fermare due volte non è un errore — succederà con inbound concorrenti (due segnali di stop quasi simultanei). Il primo motivo resta quello valido.</summary>
    public void Stop(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (Status != EnrollmentStatus.Attiva)
        {
            return;
        }

        Status = EnrollmentStatus.Interrotta;
        StopReason = reason;
        NextStepDueAt = null;
    }

    /// <summary>
    /// Riprogramma senza avanzare (blocco guard-rail temporaneo, es. quiet hours/cap
    /// giornaliero): <see cref="CurrentStep"/> resta invariato, si ritenta al prossimo giro e
    /// nessun passo viene saltato.
    /// </summary>
    public void Reschedule(DateTime nextStepDueAt)
    {
        if (Status != EnrollmentStatus.Attiva)
        {
            throw new InvalidOperationException($"L'iscrizione è in stato {Status}: non può essere riprogrammata.");
        }

        NextStepDueAt = nextStepDueAt;
    }

    public void Complete()
    {
        if (Status != EnrollmentStatus.Attiva)
        {
            throw new InvalidOperationException($"L'iscrizione è in stato {Status}: non può essere completata.");
        }

        Status = EnrollmentStatus.Completata;
        NextStepDueAt = null;
    }
}
