using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Guardrails;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Guardrails;

/// <summary>T12.2 — un unit test per ogni guard-rail (isolato) più le combinazioni esplicite richieste dai criteri di accettazione.</summary>
public class GuardrailEvaluatorTests : IAsyncLifetime
{
    // Mercoledì, così i test su altre regole non inciampano mai nel guard-rail weekend per sbaglio.
    private static readonly DateTime AWeekdayNoon = new(2026, 8, 19, 11, 0, 0, DateTimeKind.Utc); // 13:00 Europe/Rome (CEST)

    private static readonly GuardrailThresholds DefaultThresholds = new(
        DailyCap: 25, SentToday: 0, PerDomainWeeklyCap: 2, PerCompanyActiveContactsCap: 2,
        QuietHoursStart: 8, QuietHoursEnd: 19, SendOnWeekends: false, TimeZoneId: "Europe/Rome",
        PerContactWindowDays: 14, MaxTouchesPerContact: 3);

    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private IContactRepository _contactRepository = null!;
    private IActivityService _activityService = null!;
    private IUnitOfWork _unitOfWork = null!;
    private GuardrailEvaluator _evaluator = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        _contactRepository = new ContactRepository(_dbContext);
        _activityService = new ActivityService(_dbContext);
        _unitOfWork = new UnitOfWork(_dbContext);
        _evaluator = new GuardrailEvaluator(_dbContext, new PlaybookRepository(_dbContext));
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    // EmailStatus.Verificata di default: i test qui esercitano G1-G3/G5/G10/G16/G17, non G7 (gate
    // email, T12.3) — un contatto Verificata attraversa quel gate senza interferenze, come i test
    // dedicati a G7/G15/Probabile in GuardrailEvaluatorEmailStatusTests fanno esplicitamente.
    private async Task<Contact> SeedContactAsync(string? email = "mario.rossi@example-test.invalid", Guid? aziendaId = null, Stage stage = Stage.Nuovo, EmailStatus emailStatus = EmailStatus.Verificata)
    {
        var contact = Contact.Create("TestCo", "Mario Rossi", "Ruolo", "segmento", ContactSource.RicercaMail);
        if (email is not null)
        {
            contact.UpdateEmail(email, EmailSource.Manuale);
            contact.SetEmailStatus(emailStatus);
        }
        if (aziendaId is not null)
        {
            contact.AssignToAzienda(aziendaId.Value, "TestCo");
        }
        if (stage != Stage.Nuovo)
        {
            contact.SetStage(stage);
        }
        await _contactRepository.AddAsync(contact);
        await _unitOfWork.SaveChangesAsync();
        return contact;
    }

    [Fact]
    public async Task EvaluateAsync_NothingBlocks_Allows()
    {
        var contact = await SeedContactAsync();

        var verdict = await _evaluator.EvaluateAsync(contact, DefaultThresholds, AWeekdayNoon);

        Assert.True(verdict.Allowed);
        Assert.Null(verdict.BlockedBy);
    }

    [Fact]
    public async Task EvaluateAsync_DailyCapReached_Blocks()
    {
        var contact = await SeedContactAsync();
        var thresholds = DefaultThresholds with { SentToday = 25, DailyCap = 25 };

        var verdict = await _evaluator.EvaluateAsync(contact, thresholds, AWeekdayNoon);

        Assert.False(verdict.Allowed);
        Assert.Equal("DailyCap", verdict.BlockedBy);
    }

    [Theory]
    [InlineData(Stage.CallFissata)]
    [InlineData(Stage.Vinto)]
    [InlineData(Stage.Perso)]
    [InlineData(Stage.NonInTarget)]
    public async Task EvaluateAsync_ExclusionStage_Blocks(Stage stage)
    {
        var contact = await SeedContactAsync(stage: stage);

        var verdict = await _evaluator.EvaluateAsync(contact, DefaultThresholds, AWeekdayNoon);

        Assert.False(verdict.Allowed);
        Assert.Equal("ExclusionStage", verdict.BlockedBy);
    }

    [Fact]
    public async Task EvaluateAsync_AziendaIsCliente_Blocks()
    {
        var verticalRepository = new VerticalRepository(_dbContext);
        var aziendaRepository = new AziendaRepository(_dbContext);
        var vertical = Vertical.Create("cqs", "CQS");
        await verticalRepository.AddAsync(vertical);
        var azienda = Azienda.Create(vertical.Id, "GiàCliente Srl", "LinkedIn");
        azienda.MarkAsClient();
        await aziendaRepository.AddAsync(azienda);
        await _unitOfWork.SaveChangesAsync();

        var contact = await SeedContactAsync(aziendaId: azienda.Id);

        var verdict = await _evaluator.EvaluateAsync(contact, DefaultThresholds, AWeekdayNoon);

        Assert.False(verdict.Allowed);
        Assert.Equal("AziendaCliente", verdict.BlockedBy);
    }

    [Fact]
    public async Task EvaluateAsync_Weekend_BlocksAsQuietHours()
    {
        var contact = await SeedContactAsync();
        var saturdayNoon = new DateTime(2026, 8, 15, 11, 0, 0, DateTimeKind.Utc); // sabato

        var verdict = await _evaluator.EvaluateAsync(contact, DefaultThresholds, saturdayNoon);

        Assert.False(verdict.Allowed);
        Assert.Equal("QuietHours", verdict.BlockedBy);
    }

    [Fact]
    public async Task EvaluateAsync_OutsideHours_BlocksAsQuietHours()
    {
        var contact = await SeedContactAsync();
        var lateEvening = new DateTime(2026, 8, 19, 21, 0, 0, DateTimeKind.Utc); // 23:00 Europe/Rome (CEST)

        var verdict = await _evaluator.EvaluateAsync(contact, DefaultThresholds, lateEvening);

        Assert.False(verdict.Allowed);
        Assert.Equal("QuietHours", verdict.BlockedBy);
    }

    [Fact]
    public async Task EvaluateAsync_QuietHours_DstSensitive_SameUtcClockTime_DifferentOutcomeAcrossDstBoundary()
    {
        // Stessa ora di orologio UTC (06:30), due date a 6 mesi di distanza: in inverno (CET, UTC+1)
        // cade alle 07:30 locali (prima dell'apertura, bloccato); in estate (CEST, UTC+2) cade alle
        // 08:30 locali (dentro la finestra, consentito). Un offset fisso sbaglierebbe uno dei due.
        var contact = await SeedContactAsync();
        var winterInstant = new DateTime(2026, 1, 15, 6, 30, 0, DateTimeKind.Utc);
        var summerInstant = new DateTime(2026, 7, 15, 6, 30, 0, DateTimeKind.Utc);

        var winterVerdict = await _evaluator.EvaluateAsync(contact, DefaultThresholds, winterInstant);
        var summerVerdict = await _evaluator.EvaluateAsync(contact, DefaultThresholds, summerInstant);

        Assert.False(winterVerdict.Allowed);
        Assert.Equal("QuietHours", winterVerdict.BlockedBy);
        Assert.True(summerVerdict.Allowed);
    }

    [Fact]
    public async Task EvaluateAsync_PerDomainWeeklyCapReached_Blocks()
    {
        var capDomain = "cap-domain-test.invalid";
        for (var i = 0; i < 2; i++)
        {
            var alreadyContacted = await SeedContactAsync($"already{i}@{capDomain}");
            await AddSentEmailActivityAsync(alreadyContacted.Id, DateTime.UtcNow.AddDays(-1));
        }
        var thirdContact = await SeedContactAsync($"third@{capDomain}");

        var verdict = await _evaluator.EvaluateAsync(thirdContact, DefaultThresholds, AWeekdayNoon);

        Assert.False(verdict.Allowed);
        Assert.Equal("PerDomainWeeklyCap", verdict.BlockedBy);
    }

    [Fact]
    public async Task EvaluateAsync_PerDomainWeeklyCapNotReached_Allows()
    {
        var domain = "under-cap-test.invalid";
        var alreadyContacted = await SeedContactAsync($"one@{domain}");
        await AddSentEmailActivityAsync(alreadyContacted.Id, DateTime.UtcNow.AddDays(-1));
        var secondContact = await SeedContactAsync($"two@{domain}");

        var verdict = await _evaluator.EvaluateAsync(secondContact, DefaultThresholds, AWeekdayNoon);

        Assert.True(verdict.Allowed);
    }

    [Fact]
    public async Task EvaluateAsync_PerCompanyActiveContactsCapReached_Blocks()
    {
        var verticalRepository = new VerticalRepository(_dbContext);
        var aziendaRepository = new AziendaRepository(_dbContext);
        var vertical = Vertical.Create("cqs2", "CQS2");
        await verticalRepository.AddAsync(vertical);
        var azienda = Azienda.Create(vertical.Id, "MoltoAttiva Srl", "LinkedIn");
        await aziendaRepository.AddAsync(azienda);
        await _unitOfWork.SaveChangesAsync();

        await SeedContactAsync("attivo1@example-test.invalid", azienda.Id, Stage.Contattato);
        await SeedContactAsync("attivo2@example-test.invalid", azienda.Id, Stage.Contattato);
        var newContact = await SeedContactAsync("nuovo@example-test.invalid", azienda.Id, Stage.Nuovo);

        var verdict = await _evaluator.EvaluateAsync(newContact, DefaultThresholds, AWeekdayNoon);

        Assert.False(verdict.Allowed);
        Assert.Equal("PerCompanyActiveContactsCap", verdict.BlockedBy);
    }

    [Fact]
    public async Task EvaluateAsync_LastTouchWithinWindow_Blocks()
    {
        var contact = await SeedContactAsync();
        await AddSentEmailActivityAsync(contact.Id, DateTime.UtcNow.AddDays(-3));

        var verdict = await _evaluator.EvaluateAsync(contact, DefaultThresholds, AWeekdayNoon);

        Assert.False(verdict.Allowed);
        Assert.Equal("PerContactWindow", verdict.BlockedBy);
    }

    [Fact]
    public async Task EvaluateAsync_MaxTouchesReached_BlocksOnceOutsideWindow()
    {
        var contact = await SeedContactAsync();
        for (var i = 0; i < 3; i++)
        {
            await AddSentEmailActivityAsync(contact.Id, AWeekdayNoon.AddDays(-20 - i));
        }

        var verdict = await _evaluator.EvaluateAsync(contact, DefaultThresholds, AWeekdayNoon);

        Assert.False(verdict.Allowed);
        Assert.Equal("MaxTouchesPerContact", verdict.BlockedBy);
    }

    [Fact]
    public async Task EvaluateAsync_DailyCapAndExclusionStageBothTrue_DailyCapWinsAsFirstCheck()
    {
        var contact = await SeedContactAsync(stage: Stage.Vinto);
        var thresholds = DefaultThresholds with { SentToday = 25, DailyCap = 25 };

        var verdict = await _evaluator.EvaluateAsync(contact, thresholds, AWeekdayNoon);

        Assert.Equal("DailyCap", verdict.BlockedBy);
    }

    private async Task AddSentEmailActivityAsync(Guid contactId, DateTime timestamp)
    {
        await _activityService.AddActivityAsync(
            contactId, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker,
            "Template: ricerca-01", timestamp, templateKey: "ricerca-01");
        await _unitOfWork.SaveChangesAsync();
    }
}
