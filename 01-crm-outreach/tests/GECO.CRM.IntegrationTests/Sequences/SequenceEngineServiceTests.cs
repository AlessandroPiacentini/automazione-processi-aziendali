using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Guardrails;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using GECO.CRM.Infrastructure.Sequences;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace GECO.CRM.IntegrationTests.Sequences;

/// <summary>T14.2 — un test per ogni condizione di stop isolatamente, più i criteri di accettazione espliciti su guard-rail/LinkedIn/kill switch.</summary>
public class SequenceEngineServiceTests : IAsyncLifetime
{
    private static readonly DateTime AWeekdayNoon = new(2026, 8, 19, 11, 0, 0, DateTimeKind.Utc); // 13:00 Europe/Rome, spalancata sotto (quiet hours 0-24)

    private static readonly GuardrailThresholds OpenThresholds = new(
        DailyCap: 100, SentToday: 0, PerDomainWeeklyCap: 100, PerCompanyActiveContactsCap: 100,
        QuietHoursStart: 0, QuietHoursEnd: 24, SendOnWeekends: true, TimeZoneId: "Europe/Rome",
        PerContactWindowDays: 0, MaxTouchesPerContact: 100, ProbableEmailDailyCap: 100, SentProbableToday: 0);

    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private IContactRepository _contactRepository = null!;
    private IVerticalRepository _verticalRepository = null!;
    private ISequenceRepository _sequenceRepository = null!;
    private ISendJobQueue _sendJobQueue = null!;
    private IReminderRepository _reminderRepository = null!;
    private IGuardrailService _guardrailService = null!;
    private GuardrailEvaluator _guardrailEvaluator = null!;
    private IUnitOfWork _unitOfWork = null!;
    private SequenceEngineService _engine = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        _contactRepository = new ContactRepository(_dbContext);
        _verticalRepository = new VerticalRepository(_dbContext);
        _sequenceRepository = new SequenceRepository(_dbContext);
        _sendJobQueue = new SendJobQueue(_dbContext);
        _reminderRepository = new ReminderRepository(_dbContext);
        _guardrailService = new GuardrailService(_dbContext, _verticalRepository, new ConfigurationBuilder().Build());
        _guardrailEvaluator = new GuardrailEvaluator(_dbContext, new PlaybookRepository(_dbContext));
        _unitOfWork = new UnitOfWork(_dbContext);
        _engine = new SequenceEngineService(_sequenceRepository, _contactRepository, _guardrailService, _guardrailEvaluator, _sendJobQueue, _reminderRepository, _unitOfWork);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task<Vertical> SeedVerticalAsync()
    {
        var vertical = Vertical.Create("dogane", "Dogane");
        await _verticalRepository.AddAsync(vertical);
        await _unitOfWork.SaveChangesAsync();
        return vertical;
    }

    private async Task<Contact> SeedContactAsync(Guid verticalId, EmailStatus emailStatus = EmailStatus.Verificata, Stage stage = Stage.Contattato)
    {
        var contact = Contact.Create("TestCo", "Mario Rossi", "Ruolo", "segmento", ContactSource.RicercaMail);
        contact.UpdateEmail("mario.rossi@example-test.invalid", EmailSource.Manuale);
        contact.SetEmailStatus(emailStatus);
        contact.AssignToVertical(verticalId);
        if (stage != Stage.Nuovo)
        {
            contact.SetStage(stage);
        }
        await _contactRepository.AddAsync(contact);
        await _unitOfWork.SaveChangesAsync();
        return contact;
    }

    private async Task<Sequence> SeedThreeStepSequenceAsync(Guid verticalId)
    {
        var sequence = Sequence.Create(verticalId, "cqs-standard", "CQS standard");
        sequence.AddStep(1, 0, "cqs-vertici", SequenceChannel.Email, StepCondition.Sempre);
        sequence.AddStep(2, 4, "cqs-follow-up-4gg", SequenceChannel.Email, StepCondition.NoReply);
        sequence.AddStep(3, 11, "cqs-follow-up-11gg-chiusura", SequenceChannel.Email, StepCondition.NoReply);
        sequence.Activate();
        await _sequenceRepository.AddAsync(sequence);
        await _unitOfWork.SaveChangesAsync();
        return sequence;
    }

    private async Task<SequenceEnrollment> SeedDueEnrollmentAsync(Contact contact, Sequence sequence, int currentStep, DateTime? nextStepDueAt = null)
    {
        var enrollment = SequenceEnrollment.Create(contact.Id, sequence.Id, currentStep, nextStepDueAt: nextStepDueAt ?? DateTime.UtcNow.AddMinutes(-1));
        await _sequenceRepository.AddEnrollmentAsync(enrollment);
        await _unitOfWork.SaveChangesAsync();
        return enrollment;
    }

    private async Task AddActivityAsync(Guid contactId, ActivityType type, DateTime timestamp, bool isAutoReply = false)
    {
        var activity = Activity.Create(contactId, type, ActivityChannel.Email, ActivityActor.Worker, null, timestamp, isAutoReply: isAutoReply);
        _dbContext.Activities.Add(activity);
        await _unitOfWork.SaveChangesAsync();
    }

    private async Task<SequenceEnrollment> ReloadAsync(Guid enrollmentId)
    {
        _dbContext.ChangeTracker.Clear();
        return (await _sequenceRepository.GetEnrollmentByIdAsync(enrollmentId))!;
    }

    // ── Condizioni di stop (2a), isolatamente ────────────────────────────────

    [Fact]
    public async Task ContactRepliedByHuman_AfterEnrollment_StopsWithRisposto_NoSecondSendJob()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        var sequence = await SeedThreeStepSequenceAsync(vertical.Id);
        var enrollment = await SeedDueEnrollmentAsync(contact, sequence, currentStep: 1); // passo 1 già inviato, in attesa del 2

        await AddActivityAsync(contact.Id, ActivityType.EmailRisposta, DateTime.UtcNow.AddMinutes(1)); // dopo EnrolledAt, non prima

        var result = await _engine.RunAsync(DateTime.UtcNow.AddMinutes(2), OpenThresholds);

        Assert.Equal(1, result.Stopped);
        var reloaded = await ReloadAsync(enrollment.Id);
        Assert.Equal(EnrollmentStatus.Interrotta, reloaded.Status);
        Assert.Equal("Risposto", reloaded.StopReason);
        Assert.Equal(0, await _dbContext.SendJobs.CountAsync()); // nessun secondo invio accodato
    }

    [Fact]
    public async Task AutoReply_DoesNotStopTheSequence_AdvancesNormally()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        var sequence = await SeedThreeStepSequenceAsync(vertical.Id);
        var enrollment = await SeedDueEnrollmentAsync(contact, sequence, currentStep: 1);

        await AddActivityAsync(contact.Id, ActivityType.EmailRisposta, DateTime.UtcNow.AddMinutes(-30), isAutoReply: true);

        var result = await _engine.RunAsync(DateTime.UtcNow, OpenThresholds);

        Assert.Equal(0, result.Stopped);
        Assert.Equal(1, result.Advanced);
        var reloaded = await ReloadAsync(enrollment.Id);
        Assert.Equal(EnrollmentStatus.Attiva, reloaded.Status);
        Assert.Equal(2, reloaded.CurrentStep);
    }

    [Fact]
    public async Task Unsubscribed_StopsImmediately()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        contact.Unsubscribe();
        await _unitOfWork.SaveChangesAsync();
        var sequence = await SeedThreeStepSequenceAsync(vertical.Id);
        var enrollment = await SeedDueEnrollmentAsync(contact, sequence, currentStep: 1);

        await _engine.RunAsync(DateTime.UtcNow, OpenThresholds);

        var reloaded = await ReloadAsync(enrollment.Id);
        Assert.Equal(EnrollmentStatus.Interrotta, reloaded.Status);
        Assert.Equal("Unsubscribed", reloaded.StopReason);
    }

    [Fact]
    public async Task HardBounce_StopsWithBounced()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id, emailStatus: EmailStatus.Bounced);
        var sequence = await SeedThreeStepSequenceAsync(vertical.Id);
        var enrollment = await SeedDueEnrollmentAsync(contact, sequence, currentStep: 1);

        await _engine.RunAsync(DateTime.UtcNow, OpenThresholds);

        var reloaded = await ReloadAsync(enrollment.Id);
        Assert.Equal(EnrollmentStatus.Interrotta, reloaded.Status);
        Assert.Equal("Bounced", reloaded.StopReason);
    }

    [Theory]
    [InlineData(Stage.CallFissata)]
    [InlineData(Stage.Vinto)]
    [InlineData(Stage.Perso)]
    [InlineData(Stage.NonInTarget)]
    public async Task ExclusionStage_StopsWithStageReason(Stage stage)
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id, stage: stage);
        var sequence = await SeedThreeStepSequenceAsync(vertical.Id);
        var enrollment = await SeedDueEnrollmentAsync(contact, sequence, currentStep: 1);

        await _engine.RunAsync(DateTime.UtcNow, OpenThresholds);

        var reloaded = await ReloadAsync(enrollment.Id);
        Assert.Equal(EnrollmentStatus.Interrotta, reloaded.Status);
        Assert.Equal($"Stage:{stage}", reloaded.StopReason);
    }

    // ── Guard-rail bloccante: riprogramma, non ferma né salta (criterio letterale) ──

    [Fact]
    public async Task GuardrailBlocks_Reschedules_CurrentStepUnchanged_NoStepSkipped()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        var sequence = await SeedThreeStepSequenceAsync(vertical.Id);
        // Data fissa (non "adesso" meno un minuto): il criterio di "dovuta" va confrontato con lo
        // stesso "now" fisso passato a RunAsync sotto, non con l'orologio reale del test.
        var lateNight = new DateTime(2026, 8, 19, 23, 0, 0, DateTimeKind.Utc); // 01:00 Europe/Rome (CEST) il giorno dopo — fuori da 8-19
        var enrollment = await SeedDueEnrollmentAsync(contact, sequence, currentStep: 1, nextStepDueAt: lateNight.AddDays(-1));

        // Quiet hours chiuse (8-19) e ora fuori da quella finestra → G5 blocca, non Terminal.
        var closedThresholds = OpenThresholds with { QuietHoursStart = 8, QuietHoursEnd = 19 };

        var result = await _engine.RunAsync(lateNight, closedThresholds);

        Assert.Equal(1, result.Rescheduled);
        Assert.Equal(0, result.Stopped);
        var reloaded = await ReloadAsync(enrollment.Id);
        Assert.Equal(EnrollmentStatus.Attiva, reloaded.Status);
        Assert.Equal(1, reloaded.CurrentStep); // invariato — nessun passo saltato
        Assert.NotNull(reloaded.NextStepDueAt);
        Assert.Equal(0, await _dbContext.SendJobs.CountAsync());
    }

    // ── Passo LinkedInManuale: Reminder creato, zero SendJob (criterio letterale) ──

    [Fact]
    public async Task LinkedInManualeStep_CreatesReminder_NoSendJob()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        var sequence = Sequence.Create(vertical.Id, "dogane-linkedin", "Dogane con passo LinkedIn");
        sequence.AddStep(1, 0, "dogane-vertici", SequenceChannel.Email, StepCondition.Sempre);
        sequence.AddStep(2, 5, "dogane-linkedin-followup", SequenceChannel.LinkedInManuale, StepCondition.NoReply);
        sequence.Activate();
        await _sequenceRepository.AddAsync(sequence);
        await _unitOfWork.SaveChangesAsync();
        var enrollment = await SeedDueEnrollmentAsync(contact, sequence, currentStep: 1);

        var result = await _engine.RunAsync(DateTime.UtcNow, OpenThresholds);

        Assert.Equal(1, result.Advanced);
        Assert.Equal(0, await _dbContext.SendJobs.CountAsync());
        var reminders = await _reminderRepository.GetOpenAsync();
        var reminder = Assert.Single(reminders);
        Assert.Equal(contact.Id, reminder.ContactId);
        Assert.Contains("LinkedIn", reminder.Text);

        var reloaded = await ReloadAsync(enrollment.Id);
        Assert.Equal(2, reloaded.CurrentStep);
    }

    // ── Kill switch attivo: nessun avanzamento, nessuna iscrizione chiusa (criterio letterale) ──

    [Fact]
    public async Task KillSwitchActive_NoAdvancement_NoEnrollmentClosed()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        var sequence = await SeedThreeStepSequenceAsync(vertical.Id);
        var enrollment = await SeedDueEnrollmentAsync(contact, sequence, currentStep: 1);

        await _guardrailService.DisableAsync(GuardrailService.GlobalScope, "test", "Alessandro");

        var result = await _engine.RunAsync(DateTime.UtcNow, OpenThresholds);

        Assert.Equal(1, result.Skipped);
        Assert.Equal(0, result.Stopped);
        Assert.Equal(0, result.Advanced);
        var reloaded = await ReloadAsync(enrollment.Id);
        Assert.Equal(EnrollmentStatus.Attiva, reloaded.Status);
        Assert.Equal(1, reloaded.CurrentStep);
        Assert.Equal(0, await _dbContext.SendJobs.CountAsync());
    }

    // ── Percorso normale: avanzamento ed enqueue ────────────────────────────────

    [Fact]
    public async Task NormalStep_EnqueuesSendJob_AdvancesCurrentStepAndReschedules()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        var sequence = await SeedThreeStepSequenceAsync(vertical.Id);
        var enrollment = await SeedDueEnrollmentAsync(contact, sequence, currentStep: 1);

        var result = await _engine.RunAsync(DateTime.UtcNow, OpenThresholds);

        Assert.Equal(1, result.Advanced);
        var job = await _dbContext.SendJobs.SingleAsync();
        Assert.Equal("cqs-follow-up-4gg", job.TemplateKey);
        Assert.Equal(enrollment.Id, job.EnrollmentId);
        Assert.Equal(2, job.SequenceStepOrder);

        var reloaded = await ReloadAsync(enrollment.Id);
        Assert.Equal(2, reloaded.CurrentStep);
        Assert.NotNull(reloaded.NextStepDueAt);
    }

    [Fact]
    public async Task LastStepProcessed_CompletesEnrollment()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        var sequence = await SeedThreeStepSequenceAsync(vertical.Id);
        var enrollment = await SeedDueEnrollmentAsync(contact, sequence, currentStep: 2); // manca solo il passo 3

        var result = await _engine.RunAsync(DateTime.UtcNow, OpenThresholds);

        Assert.Equal(1, result.Advanced);
        var reloaded = await ReloadAsync(enrollment.Id);
        Assert.Equal(EnrollmentStatus.Completata, reloaded.Status);
        Assert.Equal(3, reloaded.CurrentStep);
        Assert.Null(reloaded.NextStepDueAt);
    }

    [Fact]
    public async Task NoStepAfterCurrent_CompletesWithoutSending()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        var sequence = await SeedThreeStepSequenceAsync(vertical.Id);
        var enrollment = await SeedDueEnrollmentAsync(contact, sequence, currentStep: 3); // già tutti i passi consumati

        var result = await _engine.RunAsync(DateTime.UtcNow, OpenThresholds);

        Assert.Equal(1, result.Completed);
        Assert.Equal(0, await _dbContext.SendJobs.CountAsync());
        var reloaded = await ReloadAsync(enrollment.Id);
        Assert.Equal(EnrollmentStatus.Completata, reloaded.Status);
    }
}
