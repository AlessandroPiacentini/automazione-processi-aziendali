using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Anomalies;
using GECO.CRM.Infrastructure.Guardrails;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace GECO.CRM.IntegrationTests.Anomalies;

/// <summary>T12.7 — un test per ogni soglia (incluso il caso sotto il minimo di campioni), più i criteri di accettazione espliciti su escalation/riabilitazione.</summary>
public class AnomalyDetectorTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 8, 20, 12, 0, 0, DateTimeKind.Utc);

    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private IContactRepository _contactRepository = null!;
    private IVerticalRepository _verticalRepository = null!;
    private ISendJobQueue _sendJobQueue = null!;
    private IEscalationRepository _escalationRepository = null!;
    private IGuardrailService _guardrailService = null!;
    private IUnitOfWork _unitOfWork = null!;
    private AnomalyDetector _detector = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        _contactRepository = new ContactRepository(_dbContext);
        _verticalRepository = new VerticalRepository(_dbContext);
        _sendJobQueue = new SendJobQueue(_dbContext);
        _escalationRepository = new EscalationRepository(_dbContext);
        _guardrailService = new GuardrailService(_dbContext, _verticalRepository, new ConfigurationBuilder().Build());
        _unitOfWork = new UnitOfWork(_dbContext);
        _detector = new AnomalyDetector(_dbContext, _sendJobQueue, _guardrailService, _verticalRepository, _escalationRepository, _unitOfWork);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task<Vertical> SeedVerticalAsync(string key = "dogane")
    {
        var vertical = Vertical.Create(key, key);
        await _verticalRepository.AddAsync(vertical);
        await _unitOfWork.SaveChangesAsync();
        return vertical;
    }

    private async Task<Contact> SeedContactAsync(Guid? verticalId = null)
    {
        var contact = Contact.Create("TestCo", "Mario Rossi", "Ruolo", "segmento", ContactSource.RicercaMail);
        if (verticalId is not null)
        {
            contact.AssignToVertical(verticalId.Value);
        }
        await _contactRepository.AddAsync(contact);
        await _unitOfWork.SaveChangesAsync();
        return contact;
    }

    private async Task AddActivityAsync(Guid contactId, ActivityType type, DateTime timestamp, ActivityOutcome? outcome = null)
    {
        var activity = Activity.Create(contactId, type, ActivityChannel.Email, ActivityActor.Worker, null, timestamp, outcome);
        _dbContext.Activities.Add(activity);
        await _unitOfWork.SaveChangesAsync();
    }

    /// <summary>AgentRun.StartedAt è impostato a DateTime.UtcNow alla creazione — va retrodatato via SQL diretto per allinearlo a <see cref="Now"/>, stessa tecnica già usata altrove in questa sessione per i test a data fissa.</summary>
    private async Task SeedAgentRunAsync(double costUnits, DateTime startedAt)
    {
        var run = AgentRun.Create("Analysis", AgentRole.Researcher, "manual:test");
        run.Complete("test", costUnits);
        _dbContext.AgentRuns.Add(run);
        await _unitOfWork.SaveChangesAsync();

        await _dbContext.Database.ExecuteSqlInterpolatedAsync($"UPDATE AgentRuns SET StartedAt = {startedAt} WHERE Id = {run.Id}");
        _dbContext.ChangeTracker.Clear();
    }

    // ── Bounce rate (G18/1) ──────────────────────────────────────────────────────

    [Fact]
    public async Task BounceRate_UnderMinimumSampleSize_DoesNotTrigger()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        // 3 invii, 1 bounce = 33% — ben sopra il 10%, ma sotto la soglia minima di 10 campioni: rumore, non un segnale.
        for (var i = 0; i < 3; i++)
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailInviata, Now.AddHours(-i));
        }
        await AddActivityAsync(contact.Id, ActivityType.EmailBounce, Now.AddHours(-1));

        var result = await _detector.RunAsync(Now);

        Assert.Empty(result.Actions);
        Assert.True(await _guardrailService.IsSendingEnabledAsync(vertical.Id));
    }

    [Fact]
    public async Task BounceRate_OverThreshold_DisablesVertical_OpensUrgentEscalationWithNumbers()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        for (var i = 0; i < 10; i++)
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailInviata, Now.AddHours(-i));
        }
        for (var i = 0; i < 2; i++) // 2/10 = 20% > 10%
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailBounce, Now.AddHours(-i));
        }

        var result = await _detector.RunAsync(Now);

        Assert.Single(result.Actions);
        Assert.Contains("2/10", result.Actions[0]);
        Assert.False(await _guardrailService.IsSendingEnabledAsync(vertical.Id));

        var escalations = await _escalationRepository.GetOpenAsync();
        var escalation = Assert.Single(escalations);
        Assert.Equal(EscalationSeverity.Urgente, escalation.Severity);
        Assert.Equal(EscalationType.SogliaMetrica, escalation.Type);
        Assert.Contains("2/10", escalation.Question);
    }

    [Fact]
    public async Task BounceRate_AtOrBelowThreshold_DoesNotTrigger()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        for (var i = 0; i < 10; i++)
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailInviata, Now.AddHours(-i));
        }
        await AddActivityAsync(contact.Id, ActivityType.EmailBounce, Now.AddHours(-1)); // 1/10 = 10%, non > 10%

        var result = await _detector.RunAsync(Now);

        Assert.Empty(result.Actions);
        Assert.True(await _guardrailService.IsSendingEnabledAsync(vertical.Id));
    }

    // ── Disiscrizioni (G18/2) ────────────────────────────────────────────────────

    [Fact]
    public async Task Unsubscribes_UnderThreshold_DoesNotTrigger()
    {
        for (var i = 0; i < 2; i++)
        {
            var contact = await SeedContactAsync();
            contact.Unsubscribe();
            await _unitOfWork.SaveChangesAsync();
        }

        var result = await _detector.RunAsync(Now);

        Assert.Empty(result.Actions);
        Assert.True(await _guardrailService.IsSendingEnabledAsync(null));
    }

    [Fact]
    public async Task Unsubscribes_AtThreshold_DisablesGlobally()
    {
        for (var i = 0; i < 3; i++)
        {
            var contact = await SeedContactAsync();
            contact.Unsubscribe();
            await _unitOfWork.SaveChangesAsync();
        }

        var result = await _detector.RunAsync(Now);

        Assert.Single(result.Actions);
        Assert.False(await _guardrailService.IsSendingEnabledAsync(null));
    }

    // ── Risposte ostili (G18/3) ──────────────────────────────────────────────────

    [Fact]
    public async Task HostileReplies_UnderThreshold_DoesNotTrigger()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        await AddActivityAsync(contact.Id, ActivityType.EmailRisposta, Now.AddHours(-1), ActivityOutcome.Negativa);

        var result = await _detector.RunAsync(Now);

        Assert.Empty(result.Actions);
        Assert.True(await _guardrailService.IsSendingEnabledAsync(vertical.Id));
    }

    [Fact]
    public async Task HostileReplies_AtThreshold_DisablesVertical()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        await AddActivityAsync(contact.Id, ActivityType.EmailRisposta, Now.AddHours(-1), ActivityOutcome.Negativa);
        await AddActivityAsync(contact.Id, ActivityType.DmRisposta, Now.AddHours(-2), ActivityOutcome.Negativa);

        var result = await _detector.RunAsync(Now);

        Assert.Single(result.Actions);
        Assert.False(await _guardrailService.IsSendingEnabledAsync(vertical.Id));
    }

    [Fact]
    public async Task PositiveReplies_NeverCountTowardHostileThreshold()
    {
        var vertical = await SeedVerticalAsync();
        var contact = await SeedContactAsync(vertical.Id);
        for (var i = 0; i < 5; i++)
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailRisposta, Now.AddHours(-i), ActivityOutcome.Positiva);
        }

        var result = await _detector.RunAsync(Now);

        Assert.Empty(result.Actions);
        Assert.True(await _guardrailService.IsSendingEnabledAsync(vertical.Id));
    }

    // ── Fallimenti SMTP consecutivi (G18/4) ─────────────────────────────────────

    /// <summary>
    /// <paramref name="minutesAgo"/> backdatato via SQL diretto: MarkSent/MarkFailed scrivono sempre
    /// DateTime.UtcNow, e più chiamate in un ciclo stretto possono cadere sullo stesso istante (o a
    /// distanza indeterminata) — l'ordine cronologico esatto è essenziale per "consecutivi", quindi va
    /// reso deterministico, non lasciato al timing reale dell'esecuzione del test.
    /// </summary>
    private async Task SeedSendJobAsync(bool succeeded, int minutesAgo)
    {
        var contact = await SeedContactAsync();
        var job = SendJob.Create(contact.Id, "ricerca-01");
        if (succeeded)
        {
            job.MarkSent();
        }
        else
        {
            job.MarkFailed("SMTP: connessione rifiutata");
        }
        await _sendJobQueue.EnqueueAsync(job);
        await _unitOfWork.SaveChangesAsync();

        var at = Now.AddMinutes(-minutesAgo);
        if (succeeded)
        {
            await _dbContext.Database.ExecuteSqlInterpolatedAsync($"UPDATE SendJobs SET SentAt = {at} WHERE Id = {job.Id}");
        }
        else
        {
            await _dbContext.Database.ExecuteSqlInterpolatedAsync($"UPDATE SendJobs SET FailedAt = {at} WHERE Id = {job.Id}");
        }
        _dbContext.ChangeTracker.Clear();
    }

    [Fact]
    public async Task ConsecutiveSmtpFailures_UnderThreshold_DoesNotTrigger()
    {
        for (var i = 0; i < 4; i++)
        {
            await SeedSendJobAsync(succeeded: false, minutesAgo: 4 - i);
        }

        var result = await _detector.RunAsync(Now);

        Assert.Empty(result.Actions);
        Assert.True(await _guardrailService.IsSendingEnabledAsync(null));
    }

    [Fact]
    public async Task ConsecutiveSmtpFailures_AtThreshold_DisablesGlobally()
    {
        for (var i = 0; i < 5; i++)
        {
            await SeedSendJobAsync(succeeded: false, minutesAgo: 5 - i);
        }

        var result = await _detector.RunAsync(Now);

        Assert.Single(result.Actions);
        Assert.False(await _guardrailService.IsSendingEnabledAsync(null));
    }

    [Fact]
    public async Task SuccessfulSendBreaksTheFailureStreak()
    {
        for (var i = 0; i < 4; i++)
        {
            await SeedSendJobAsync(succeeded: false, minutesAgo: 9 - i); // 9,8,7,6 minuti fa — i più vecchi
        }
        await SeedSendJobAsync(succeeded: true, minutesAgo: 5); // interrompe la serie
        for (var i = 0; i < 4; i++)
        {
            await SeedSendJobAsync(succeeded: false, minutesAgo: 4 - i); // 4,3,2,1 minuti fa — solo questi 4 sono "consecutivi" dal più recente
        }

        var result = await _detector.RunAsync(Now);

        Assert.Empty(result.Actions);
        Assert.True(await _guardrailService.IsSendingEnabledAsync(null));
    }

    // ── Calo reply rate (G18/5, solo escalation) ────────────────────────────────

    [Fact]
    public async Task ReplyRateDrop_UnderMinimum30dSamples_DoesNotTrigger()
    {
        var contact = await SeedContactAsync();
        for (var i = 0; i < 10; i++) // sotto la soglia minima di 30 invii nella finestra a 30gg
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailInviata, Now.AddDays(-2).AddHours(-i));
        }

        var result = await _detector.RunAsync(Now);

        Assert.Empty(result.Actions);
        var escalations = await _escalationRepository.GetOpenAsync();
        Assert.Empty(escalations);
    }

    [Fact]
    public async Task ReplyRateDrop_BelowHalfOf30dAverage_OpensEscalation_NeverDisables()
    {
        var contact = await SeedContactAsync();

        // 30 invii nella finestra a 30gg (uno al giorno, i=0..29) → soddisfa la soglia minima di 30.
        for (var i = 0; i < 30; i++)
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailInviata, Now.AddDays(-i).AddHours(-1));
        }
        // 10 risposte, tutte oltre i 7 giorni (i=10..28 a passi di 2) → reply rate 30gg = 10/30 ≈ 33%.
        for (var i = 10; i < 30; i += 2)
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailRisposta, Now.AddDays(-i).AddHours(1));
        }
        // Nella finestra a 7gg (i=0..6, 7 invii) nessuna risposta → reply rate 7gg = 0%, sotto il 50% del 33%.

        var result = await _detector.RunAsync(Now);

        Assert.Single(result.Actions);
        Assert.True(await _guardrailService.IsSendingEnabledAsync(null)); // mai disabilitato, solo un segnale

        var escalations = await _escalationRepository.GetOpenAsync();
        var escalation = Assert.Single(escalations);
        Assert.Equal(EscalationSeverity.Decisione, escalation.Severity); // non Urgente: non è un'emergenza
        Assert.Equal(EscalationType.SogliaMetrica, escalation.Type);
    }

    // ── Nessuna riabilitazione automatica ────────────────────────────────────────

    [Fact]
    public async Task RepeatedRuns_AfterAutomaticDisable_NeverReEnable_NorReopenEscalation()
    {
        for (var i = 0; i < 3; i++)
        {
            var contact = await SeedContactAsync();
            contact.Unsubscribe();
            await _unitOfWork.SaveChangesAsync();
        }

        await _detector.RunAsync(Now);
        Assert.False(await _guardrailService.IsSendingEnabledAsync(null));

        // Girato di nuovo più volte (come farebbe il Worker ogni tick): resta disabilitato, nessuna
        // seconda escalation identica aperta — l'anomalia ha già prodotto il suo effetto una volta.
        await _detector.RunAsync(Now.AddMinutes(5));
        await _detector.RunAsync(Now.AddMinutes(10));

        Assert.False(await _guardrailService.IsSendingEnabledAsync(null));
        var escalations = await _escalationRepository.GetOpenAsync();
        Assert.Single(escalations);
    }

    // ── Costo per risposta (T15.3 punto 4, solo escalation) ─────────────────────

    [Fact]
    public async Task CostPerReplySpike_Over50PercentWithEnoughReplies_OpensEscalationWithNumbers()
    {
        var contact = await SeedContactAsync();
        // Finestra 8-37gg fa: 10 risposte, 50 unità di costo -> 5 unità/risposta di baseline.
        for (var i = 0; i < 10; i++)
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailRisposta, Now.AddDays(-10).AddHours(-i));
        }
        await SeedAgentRunAsync(50, Now.AddDays(-10));
        // Ultimi 7gg: 10 risposte, 100 unità di costo -> 10 unità/risposta, oltre il +50% di 5 (7.5).
        for (var i = 0; i < 10; i++)
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailRisposta, Now.AddDays(-1).AddHours(-i));
        }
        await SeedAgentRunAsync(100, Now.AddDays(-1));

        var result = await _detector.RunAsync(Now);

        Assert.Single(result.Actions);
        Assert.Contains("10.00", result.Actions[0]);
        Assert.True(await _guardrailService.IsSendingEnabledAsync(null)); // mai disabilitato, solo un segnale

        var escalations = await _escalationRepository.GetOpenAsync();
        var escalation = Assert.Single(escalations);
        Assert.Equal(EscalationSeverity.Decisione, escalation.Severity);
        Assert.Equal(EscalationType.SogliaMetrica, escalation.Type);
    }

    [Fact]
    public async Task CostPerReplySpike_UnderThreshold_DoesNotTrigger()
    {
        var contact = await SeedContactAsync();
        for (var i = 0; i < 10; i++)
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailRisposta, Now.AddDays(-10).AddHours(-i));
        }
        await SeedAgentRunAsync(50, Now.AddDays(-10)); // baseline 5 unità/risposta
        for (var i = 0; i < 10; i++)
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailRisposta, Now.AddDays(-1).AddHours(-i));
        }
        await SeedAgentRunAsync(60, Now.AddDays(-1)); // 6 unità/risposta, sotto la soglia +50% (7.5)

        var result = await _detector.RunAsync(Now);

        Assert.Empty(result.Actions);
        var escalations = await _escalationRepository.GetOpenAsync();
        Assert.Empty(escalations);
    }

    [Fact]
    public async Task CostPerReplySpike_TooFewRepliesIn7d_DoesNotTriggerEvenIfRatioExceeded()
    {
        var contact = await SeedContactAsync();
        for (var i = 0; i < 10; i++)
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailRisposta, Now.AddDays(-10).AddHours(-i));
        }
        await SeedAgentRunAsync(50, Now.AddDays(-10)); // baseline 5 unità/risposta
        for (var i = 0; i < 9; i++) // sotto il minimo di 10 risposte nella finestra a 7gg
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailRisposta, Now.AddDays(-1).AddHours(-i));
        }
        await SeedAgentRunAsync(100, Now.AddDays(-1)); // rapporto altissimo, ma sotto il campione minimo

        var result = await _detector.RunAsync(Now);

        Assert.Empty(result.Actions);
        var escalations = await _escalationRepository.GetOpenAsync();
        Assert.Empty(escalations);
    }

    [Fact]
    public async Task CostPerReplySpike_ZeroBaselineReplies_DoesNotTrigger_NotCalculable()
    {
        var contact = await SeedContactAsync();
        // Nessuna risposta nella finestra 8-37gg: baseline non calcolabile.
        for (var i = 0; i < 10; i++)
        {
            await AddActivityAsync(contact.Id, ActivityType.EmailRisposta, Now.AddDays(-1).AddHours(-i));
        }
        await SeedAgentRunAsync(100, Now.AddDays(-1));

        var result = await _detector.RunAsync(Now);

        Assert.Empty(result.Actions);
        var escalations = await _escalationRepository.GetOpenAsync();
        Assert.Empty(escalations);
    }
}
