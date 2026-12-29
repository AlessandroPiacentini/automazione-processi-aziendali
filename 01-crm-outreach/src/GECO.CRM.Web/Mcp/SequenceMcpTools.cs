using System.ComponentModel;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

/// <summary>Comando e visibilità sul motore di sequenza.</summary>
[McpServerToolType]
public static class SequenceMcpTools
{
    [McpServerTool(Name = "outreach_list_sequences"), Description("Elenca le sequenze (con i passi), opzionalmente filtrate per verticale.")]
    public static async Task<IReadOnlyList<McpSequenceDto>> ListSequences(
        ISequenceRepository sequenceRepository,
        IVerticalRepository verticalRepository,
        [Description("Chiave del verticale; omessa = tutte.")] string? verticalKey = null,
        CancellationToken cancellationToken = default)
    {
        Guid? verticalId = null;
        if (!string.IsNullOrWhiteSpace(verticalKey))
        {
            var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
                ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");
            verticalId = vertical.Id;
        }

        var sequences = await sequenceRepository.ListAsync(verticalId, cancellationToken);
        return sequences.Select(ToDto).ToList();
    }

    [McpServerTool(Name = "outreach_upsert_sequence"), Description(
        "Crea una sequenza (se key non esiste) o aggiorna nome/stato di una esistente. Per i passi usa outreach_upsert_sequence_step.")]
    public static async Task<McpSequenceDto> UpsertSequence(
        ISequenceRepository sequenceRepository,
        IVerticalRepository verticalRepository,
        IUnitOfWork unitOfWork,
        string key,
        [Description("Obbligatorio per creare una nuova sequenza.")] string? verticalKey = null,
        [Description("Obbligatorio per creare; se passato su una esistente la rinomina.")] string? name = null,
        [Description("true = attiva, false = disattiva, omesso = invariato.")] bool? isActive = null,
        CancellationToken cancellationToken = default)
    {
        var sequence = await sequenceRepository.GetByKeyAsync(key, cancellationToken);

        if (sequence is null)
        {
            if (string.IsNullOrWhiteSpace(verticalKey))
            {
                throw new McpException("verticalKey è obbligatorio per creare una nuova sequenza.");
            }
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new McpException("name è obbligatorio per creare una nuova sequenza.");
            }

            var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
                ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");

            sequence = Sequence.Create(vertical.Id, key, name);
            await sequenceRepository.AddAsync(sequence, cancellationToken);
        }
        else if (!string.IsNullOrWhiteSpace(name))
        {
            sequence.Rename(name);
        }

        if (isActive is true)
        {
            sequence.Activate();
        }
        else if (isActive is false)
        {
            sequence.Deactivate();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(sequence);
    }

    [McpServerTool(Name = "outreach_upsert_sequence_step"), Description(
        "Aggiunge un passo a una sequenza esistente — solo inserimento: se order esiste già, errore (nessun aggiornamento in-place di un passo esistente, oggi).")]
    public static async Task<McpSequenceDto> UpsertSequenceStep(
        ISequenceRepository sequenceRepository,
        IUnitOfWork unitOfWork,
        string sequenceKey,
        int order,
        int delayDays,
        string templateKey,
        [Description("Email, LinkedInManuale.")] string channel,
        [Description("Sempre, NoReply.")] string condition,
        CancellationToken cancellationToken = default)
    {
        var sequence = await sequenceRepository.GetByKeyAsync(sequenceKey, cancellationToken)
            ?? throw new McpException($"Sequenza '{sequenceKey}' non trovata.");

        if (!Enum.TryParse<SequenceChannel>(channel, true, out var channelValue))
        {
            throw new McpException($"channel '{channel}' non valido.");
        }
        if (!Enum.TryParse<StepCondition>(condition, true, out var conditionValue))
        {
            throw new McpException($"condition '{condition}' non valido.");
        }

        try
        {
            sequence.AddStep(order, delayDays, templateKey, channelValue, conditionValue);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new McpException(ex.Message, ex);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(sequence);
    }

    [McpServerTool(Name = "outreach_enroll_contact"), Description(
        "Iscrive un contatto a una sequenza, dal passo 1 non consumato. Errore se il contatto ha già un'iscrizione Attiva (mai un secondo record).")]
    public static async Task<McpSequenceEnrollmentDto> EnrollContact(
        IContactRepository contactRepository,
        ISequenceRepository sequenceRepository,
        IUnitOfWork unitOfWork,
        string contactId,
        string sequenceKey,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        var contact = await contactRepository.GetByIdAsync(id, includeActivities: false, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");

        var sequence = await sequenceRepository.GetByKeyAsync(sequenceKey, cancellationToken)
            ?? throw new McpException($"Sequenza '{sequenceKey}' non trovata.");

        var existing = await sequenceRepository.GetActiveEnrollmentForContactAsync(contact.Id, cancellationToken);
        if (existing is not null)
        {
            throw new McpException($"Il contatto {contactId} ha già un'iscrizione attiva (sequenza {existing.SequenceId}, passo {existing.CurrentStep}). Interrompila prima con outreach_stop_enrollment.");
        }

        var firstStep = sequence.Steps.SingleOrDefault(s => s.Order == 1)
            ?? throw new McpException($"La sequenza '{sequenceKey}' non ha un passo 1: nessun passo da eseguire.");

        var enrollment = SequenceEnrollment.Create(contact.Id, sequence.Id, currentStep: 0, nextStepDueAt: DateTime.UtcNow.AddDays(firstStep.DelayDays));
        await sequenceRepository.AddEnrollmentAsync(enrollment, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ToDto(enrollment);
    }

    [McpServerTool(Name = "outreach_stop_enrollment"), Description("Interrompe l'iscrizione attiva di un contatto — errore chiaro se non ne ha una.")]
    public static async Task<McpSequenceEnrollmentDto> StopEnrollment(
        IContactRepository contactRepository,
        ISequenceRepository sequenceRepository,
        IUnitOfWork unitOfWork,
        string contactId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        var contact = await contactRepository.GetByIdAsync(id, includeActivities: false, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");

        var enrollment = await sequenceRepository.GetActiveEnrollmentForContactAsync(contact.Id, cancellationToken)
            ?? throw new McpException($"Il contatto {contactId} non ha un'iscrizione attiva da interrompere.");

        try
        {
            enrollment.Stop(reason);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(enrollment);
    }

    [McpServerTool(Name = "outreach_list_enrollments"), Description("Elenca le iscrizioni a sequenza, filtrabili per verticale e stato, paginate.")]
    public static async Task<McpSequenceEnrollmentPageDto> ListEnrollments(
        ISequenceRepository sequenceRepository,
        IVerticalRepository verticalRepository,
        string? verticalKey = null,
        [Description("Attiva, Completata, Interrotta.")] string? status = null,
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        Guid? verticalId = null;
        if (!string.IsNullOrWhiteSpace(verticalKey))
        {
            var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
                ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");
            verticalId = vertical.Id;
        }

        EnrollmentStatus? statusValue = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<EnrollmentStatus>(status, true, out var parsed))
            {
                throw new McpException($"status '{status}' non valido.");
            }
            statusValue = parsed;
        }

        var result = await sequenceRepository.SearchEnrollmentsAsync(
            new SequenceEnrollmentSearchQuery(verticalId, statusValue, page, pageSize), cancellationToken);

        return new McpSequenceEnrollmentPageDto(result.Items.Select(ToDto).ToList(), result.TotalCount, result.Page, result.PageSize);
    }

    private static Guid ParseGuidOrThrow(string contactId) =>
        Guid.TryParse(contactId, out var id) ? id : throw new McpException($"contactId '{contactId}' non è un Guid valido.");

    private static McpSequenceDto ToDto(Sequence s) => new(
        s.Id, s.VerticalId, s.Key, s.Name, s.IsActive, s.Version,
        s.Steps.OrderBy(step => step.Order).Select(ToDto).ToList());

    private static McpSequenceStepDto ToDto(SequenceStep step) => new(
        step.Id, step.Order, step.DelayDays, step.TemplateKey, step.Channel.ToString(), step.Condition.ToString());

    private static McpSequenceEnrollmentDto ToDto(SequenceEnrollment e) => new(
        e.Id, e.ContactId, e.SequenceId, e.CurrentStep, e.NextStepDueAt, e.Status.ToString(), e.StopReason, e.EnrolledAt);
}
