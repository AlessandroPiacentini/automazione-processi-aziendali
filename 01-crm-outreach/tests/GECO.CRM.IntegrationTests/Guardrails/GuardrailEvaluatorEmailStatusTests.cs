using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Guardrails;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Guardrails;

/// <summary>T12.3 — G7 (gate sullo stato email) e G15 (quarantena dominio), separati da GuardrailEvaluatorTests (T12.2) per isolare i due gruppi di criteri di accettazione.</summary>
public class GuardrailEvaluatorEmailStatusTests : IAsyncLifetime
{
    private static readonly DateTime AWeekdayNoon = new(2026, 8, 19, 11, 0, 0, DateTimeKind.Utc);

    private static readonly GuardrailThresholds DefaultThresholds = new(
        DailyCap: 25, SentToday: 0, PerDomainWeeklyCap: 100, PerCompanyActiveContactsCap: 100,
        QuietHoursStart: 8, QuietHoursEnd: 19, SendOnWeekends: false, TimeZoneId: "Europe/Rome",
        PerContactWindowDays: 14, MaxTouchesPerContact: 100, ProbableEmailDailyCap: 5, SentProbableToday: 0);

    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private IContactRepository _contactRepository = null!;
    private IVerticalRepository _verticalRepository = null!;
    private IPlaybookRepository _playbookRepository = null!;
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
        _verticalRepository = new VerticalRepository(_dbContext);
        _playbookRepository = new PlaybookRepository(_dbContext);
        _unitOfWork = new UnitOfWork(_dbContext);
        _evaluator = new GuardrailEvaluator(_dbContext, _playbookRepository);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task<Contact> SeedContactAsync(EmailStatus emailStatus, string email = "mario.rossi@example-test.invalid", Guid? verticalId = null)
    {
        var contact = Contact.Create("TestCo", "Mario Rossi", "Ruolo", "segmento", ContactSource.RicercaMail);
        contact.UpdateEmail(email, EmailSource.Manuale);
        contact.SetEmailStatus(emailStatus);
        if (verticalId is not null)
        {
            contact.AssignToVertical(verticalId.Value);
        }
        await _contactRepository.AddAsync(contact);
        await _unitOfWork.SaveChangesAsync();
        return contact;
    }

    [Theory]
    [InlineData(EmailStatus.DaReperire)]
    [InlineData(EmailStatus.NonValida)]
    [InlineData(EmailStatus.Bounced)]
    public async Task EvaluateAsync_UnsendableEmailStatus_RejectsAsTerminal(EmailStatus status)
    {
        var contact = await SeedContactAsync(status);

        var verdict = await _evaluator.EvaluateAsync(contact, DefaultThresholds, AWeekdayNoon);

        Assert.False(verdict.Allowed);
        Assert.Equal("EmailStatus", verdict.BlockedBy);
        Assert.True(verdict.Terminal);
    }

    [Theory]
    [InlineData(EmailStatus.Verificata)]
    [InlineData(EmailStatus.Consegnata)]
    public async Task EvaluateAsync_AlwaysSendableEmailStatus_Allows(EmailStatus status)
    {
        var contact = await SeedContactAsync(status);

        var verdict = await _evaluator.EvaluateAsync(contact, DefaultThresholds, AWeekdayNoon);

        Assert.True(verdict.Allowed);
    }

    [Fact]
    public async Task EvaluateAsync_ProbabileWithoutVertical_Blocks_NotTerminal()
    {
        var contact = await SeedContactAsync(EmailStatus.Probabile);

        var verdict = await _evaluator.EvaluateAsync(contact, DefaultThresholds, AWeekdayNoon);

        Assert.False(verdict.Allowed);
        Assert.Equal("ProbableEmailNotAllowed", verdict.BlockedBy);
        Assert.False(verdict.Terminal);
    }

    [Fact]
    public async Task EvaluateAsync_ProbabileWithVerticalButPlaybookDoesNotAllow_Blocks()
    {
        var vertical = Vertical.Create("cqs", "CQS");
        await _verticalRepository.AddAsync(vertical);
        var playbook = Playbook.Create(vertical.Id, """{"soglie": {"cap_giornaliero": 25}}""", "iniziale", "Alessandro", "v1");
        await _playbookRepository.AddAsync(playbook);
        await _unitOfWork.SaveChangesAsync();

        var contact = await SeedContactAsync(EmailStatus.Probabile, verticalId: vertical.Id);

        var verdict = await _evaluator.EvaluateAsync(contact, DefaultThresholds, AWeekdayNoon);

        Assert.False(verdict.Allowed);
        Assert.Equal("ProbableEmailNotAllowed", verdict.BlockedBy);
    }

    [Fact]
    public async Task EvaluateAsync_ProbabileWithPlaybookAllowingIt_AndUnderCap_Allows()
    {
        var vertical = Vertical.Create("cqs2", "CQS2");
        await _verticalRepository.AddAsync(vertical);
        var playbook = Playbook.Create(vertical.Id, """{"soglie": {"cap_giornaliero": 25, "consenti_email_probabili": true}}""", "iniziale", "Alessandro", "v1");
        await _playbookRepository.AddAsync(playbook);
        await _unitOfWork.SaveChangesAsync();

        var contact = await SeedContactAsync(EmailStatus.Probabile, verticalId: vertical.Id);

        var verdict = await _evaluator.EvaluateAsync(contact, DefaultThresholds, AWeekdayNoon);

        Assert.True(verdict.Allowed);
    }

    [Fact]
    public async Task EvaluateAsync_ProbabileAllowedByPlaybook_ButOverDailyCap_Blocks()
    {
        var vertical = Vertical.Create("cqs3", "CQS3");
        await _verticalRepository.AddAsync(vertical);
        var playbook = Playbook.Create(vertical.Id, """{"soglie": {"cap_giornaliero": 25, "consenti_email_probabili": true}}""", "iniziale", "Alessandro", "v1");
        await _playbookRepository.AddAsync(playbook);
        await _unitOfWork.SaveChangesAsync();

        var contact = await SeedContactAsync(EmailStatus.Probabile, verticalId: vertical.Id);
        var overCapThresholds = DefaultThresholds with { SentProbableToday = 5, ProbableEmailDailyCap = 5 };

        var verdict = await _evaluator.EvaluateAsync(contact, overCapThresholds, AWeekdayNoon);

        Assert.False(verdict.Allowed);
        Assert.Equal("ProbableEmailDailyCap", verdict.BlockedBy);
    }

    [Fact]
    public async Task EvaluateAsync_DomainQuarantined_BlocksNonVerificata_AllowsVerificata()
    {
        const string domain = "quarantine-test.invalid";
        for (var i = 0; i < 3; i++)
        {
            var bounced = await SeedContactAsync(EmailStatus.Bounced, $"hardbounce{i}@{domain}");
            bounced.MarkBounced("550 5.1.1", BounceType.Hard);
        }
        await _unitOfWork.SaveChangesAsync();

        var consegnataContact = await SeedContactAsync(EmailStatus.Consegnata, $"consegnata@{domain}");
        var verificataContact = await SeedContactAsync(EmailStatus.Verificata, $"verificata@{domain}");

        var consegnataVerdict = await _evaluator.EvaluateAsync(consegnataContact, DefaultThresholds, AWeekdayNoon);
        var verificataVerdict = await _evaluator.EvaluateAsync(verificataContact, DefaultThresholds, AWeekdayNoon);

        Assert.False(consegnataVerdict.Allowed);
        Assert.Equal("DomainQuarantine", consegnataVerdict.BlockedBy);
        Assert.False(consegnataVerdict.Terminal);
        Assert.True(verificataVerdict.Allowed);
    }

    [Fact]
    public async Task EvaluateAsync_DomainWithTwoOrFewerHardBounces_NotQuarantined()
    {
        const string domain = "under-quarantine-threshold.invalid";
        for (var i = 0; i < 2; i++)
        {
            var bounced = await SeedContactAsync(EmailStatus.Bounced, $"hardbounce{i}@{domain}");
            bounced.MarkBounced("550 5.1.1", BounceType.Hard);
        }
        await _unitOfWork.SaveChangesAsync();

        var consegnataContact = await SeedContactAsync(EmailStatus.Consegnata, $"consegnata@{domain}");

        var verdict = await _evaluator.EvaluateAsync(consegnataContact, DefaultThresholds, AWeekdayNoon);

        Assert.True(verdict.Allowed);
    }

    [Fact]
    public async Task GetQuarantinedDomainsAsync_ListsOnlyDomainsOverThreshold()
    {
        const string quarantinedDomain = "listed-quarantine.invalid";
        const string safeDomain = "listed-safe.invalid";
        for (var i = 0; i < 3; i++)
        {
            var bounced = await SeedContactAsync(EmailStatus.Bounced, $"b{i}@{quarantinedDomain}");
            bounced.MarkBounced("550 5.1.1", BounceType.Hard);
        }
        var safeBounced = await SeedContactAsync(EmailStatus.Bounced, $"b@{safeDomain}");
        safeBounced.MarkBounced("550 5.1.1", BounceType.Hard);
        await _unitOfWork.SaveChangesAsync();

        var quarantined = await _evaluator.GetQuarantinedDomainsAsync(AWeekdayNoon);

        Assert.Contains(quarantinedDomain, quarantined);
        Assert.DoesNotContain(safeDomain, quarantined);
    }
}
