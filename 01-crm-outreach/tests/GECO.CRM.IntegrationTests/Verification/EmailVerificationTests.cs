using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Domain.Verification;
using GECO.CRM.Infrastructure.Guardrails;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using GECO.CRM.Infrastructure.Verification;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace GECO.CRM.IntegrationTests.Verification;

public class EmailVerificationTests : IAsyncLifetime
{
    private static readonly DateTime AWeekdayNoon = new(2026, 8, 19, 11, 0, 0, DateTimeKind.Utc);

    private static readonly GuardrailThresholds DefaultThresholds = new(
        DailyCap: 25, SentToday: 0, PerDomainWeeklyCap: 100, PerCompanyActiveContactsCap: 100,
        QuietHoursStart: 8, QuietHoursEnd: 19, SendOnWeekends: false, TimeZoneId: "Europe/Rome",
        PerContactWindowDays: 14, MaxTouchesPerContact: 100, ProbableEmailDailyCap: 5, SentProbableToday: 0);

    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private IContactRepository _contactRepository = null!;
    private IEmailVerificationCacheRepository _cacheRepository = null!;
    private IUnitOfWork _unitOfWork = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        _contactRepository = new ContactRepository(_dbContext);
        _cacheRepository = new EmailVerificationCacheRepository(_dbContext);
        _unitOfWork = new UnitOfWork(_dbContext);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private sealed class CountingFakeVerifier(EmailVerificationStatus status) : IEmailVerifier
    {
        public int CallCount { get; private set; }

        public Task<EmailVerificationResult> VerifyAsync(string email, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(new EmailVerificationResult(status, null, "fake", DateTime.UtcNow));
        }
    }

    private CachingEmailVerifier BuildCachingVerifier(IEmailVerifier inner, int maxPerDay = 100) =>
        new(inner, _cacheRepository, Options.Create(new EmailVerificationOptions { MaxVerificationsPerDay = maxPerDay }), _unitOfWork);

    [Fact]
    public void ExternalApiEmailVerifier_IsConfigured_TrueOnlyWhenKeyPresent()
    {
        var withKey = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["CRM_EMAIL_VERIFY_API_KEY"] = "una-chiave" }).Build();
        var withoutKey = new ConfigurationBuilder().AddInMemoryCollection([]).Build();

        Assert.True(ExternalApiEmailVerifier.IsConfigured(withKey));
        Assert.False(ExternalApiEmailVerifier.IsConfigured(withoutKey));
    }

    [Fact]
    public async Task CachingVerifier_SecondCallWithinTtl_DoesNotCallInnerAgain()
    {
        var fake = new CountingFakeVerifier(EmailVerificationStatus.Valid);
        var caching = BuildCachingVerifier(fake);

        var first = await caching.VerifyAsync("mario.rossi@example-test.invalid");
        var second = await caching.VerifyAsync("mario.rossi@example-test.invalid");

        Assert.Equal(EmailVerificationStatus.Valid, first.Status);
        Assert.Equal(EmailVerificationStatus.Valid, second.Status);
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task CachingVerifier_DifferentEmails_EachCallsInnerOnce()
    {
        var fake = new CountingFakeVerifier(EmailVerificationStatus.Valid);
        var caching = BuildCachingVerifier(fake);

        await caching.VerifyAsync("mario.rossi@example-test.invalid");
        await caching.VerifyAsync("luca.bianchi@example-test.invalid");

        Assert.Equal(2, fake.CallCount);
    }

    [Fact]
    public async Task CachingVerifier_OverDailyLimit_ReturnsRateLimited_WithoutCallingInner()
    {
        var fake = new CountingFakeVerifier(EmailVerificationStatus.Valid);
        var caching = BuildCachingVerifier(fake, maxPerDay: 1);

        var first = await caching.VerifyAsync("mario.rossi@example-test.invalid");
        var second = await caching.VerifyAsync("luca.bianchi@example-test.invalid"); // indirizzo diverso: non è un colpo di cache

        Assert.Equal(EmailVerificationStatus.Valid, first.Status);
        Assert.Equal(EmailVerificationStatus.RateLimited, second.Status);
        Assert.Equal(1, fake.CallCount); // il secondo non ha mai raggiunto il verificatore
    }

    [Fact]
    public async Task CachingVerifier_RateLimitedResult_NeverPersistedToCache()
    {
        var fake = new CountingFakeVerifier(EmailVerificationStatus.RateLimited);
        var caching = BuildCachingVerifier(fake);

        await caching.VerifyAsync("mario.rossi@example-test.invalid");

        var cached = await _cacheRepository.GetAsync("mario.rossi@example-test.invalid");
        Assert.Null(cached); // "nessun cambiamento, ritenta dopo" — un TTL di 90gg lo bloccherebbe per un trimestre
    }

    [Fact]
    public async Task ValidVerification_UpdatesContactStatus_AndPassesG7Gate()
    {
        var contact = Contact.Create("TestCo", "Mario Rossi", "Ruolo", "segmento", ContactSource.RicercaMail);
        contact.UpdateEmail("mario.rossi@example-test.invalid", EmailSource.Manuale);
        contact.SetEmailStatus(EmailStatus.Probabile); // stato provvisorio prima della verifica
        await _contactRepository.AddAsync(contact);
        await _unitOfWork.SaveChangesAsync();

        var fake = new CountingFakeVerifier(EmailVerificationStatus.Valid);
        var caching = BuildCachingVerifier(fake);

        var result = await caching.VerifyAsync(contact.Email!);
        contact.SetEmailStatus(EmailVerificationStatusMapper.ToEmailStatus(result.Status, contact.EmailStatus));
        await _unitOfWork.SaveChangesAsync();

        Assert.Equal(EmailStatus.Verificata, contact.EmailStatus);

        var evaluator = new GuardrailEvaluator(_dbContext, new PlaybookRepository(_dbContext));
        var verdict = await evaluator.EvaluateAsync(contact, DefaultThresholds, AWeekdayNoon);
        Assert.True(verdict.Allowed);
    }
}
