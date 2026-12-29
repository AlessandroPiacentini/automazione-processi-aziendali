using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using GECO.CRM.Worker.Mailing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GECO.CRM.IntegrationTests.Mailing;

/// <summary>
/// I criteri di accettazione end-to-end di T12.2/T12.3 (cap dominio, esclusione CallFissata, gate
/// email) via il vero <see cref="OutboundMailWorker"/>. Chiamano <c>ProcessQueueAsync</c> (public
/// apposta, non solo invocato da <c>ExecuteAsync</c>) **direttamente**, invece di passare per
/// <c>StartAsync</c>/polling su un <see cref="BackgroundService"/>: quel percorso, con questi stessi
/// identici test, si è dimostrato instabile in coda a suite molto lunghe, intermittente anche con
/// timeout fino a 60s — non un bug della logica invocata (il verdetto era sempre corretto quando
/// arrivava, e i 25 unit/integration test timing-indipendenti di GuardrailEvaluatorTests/
/// GuardrailEvaluatorEmailStatusTests coprono la stessa logica in isolamento senza mai fallire).
/// <c>ScheduledAt</c> è retrodatato di un secondo alla creazione di ogni SendJob: elimina anche il
/// rischio residuo di un confronto <c>ScheduledAt &lt;= DateTime.UtcNow</c> sul filo in
/// <c>ISendJobQueue.GetPendingAsync</c> quando il job viene creato e interrogato a distanza di
/// microsecondi.
/// </summary>
public class OutboundMailWorkerGuardrailTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private IContactRepository _contactRepository = null!;
    private ITemplateRepository _templateRepository = null!;
    private ISendJobQueue _queue = null!;
    private IUnitOfWork _unitOfWork = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        _contactRepository = new ContactRepository(_dbContext);
        _templateRepository = new TemplateRepository(_dbContext);
        _queue = new SendJobQueue(_dbContext);
        _unitOfWork = new UnitOfWork(_dbContext);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task PerDomainWeeklyCap_ThirdContactSameDomain_StaysInCoda_WithLastBlockedBySet()
    {
        var activityService = new ActivityService(_dbContext);
        const string domain = "worker-cap-test.invalid";

        for (var i = 0; i < 2; i++)
        {
            var alreadyContacted = await SeedContactAsync($"already{i}@{domain}");
            await activityService.AddActivityAsync(
                alreadyContacted.Id, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker,
                "Template: ricerca-01", DateTime.UtcNow.AddDays(-1), templateKey: "ricerca-01");
        }
        await _unitOfWork.SaveChangesAsync();

        var thirdContact = await SeedContactAsync($"third@{domain}");
        await SeedTemplateAsync();
        var job = SendJob.Create(thirdContact.Id, "ricerca-01", DateTime.UtcNow.AddSeconds(-1));
        await _queue.EnqueueAsync(job);
        await _unitOfWork.SaveChangesAsync();

        await BuildWorker().ProcessQueueAsync(CancellationToken.None);

        var reloaded = await LoadJobAsync(job.Id);
        Assert.Equal(SendStatus.InCoda, reloaded.Status);
        Assert.Equal("PerDomainWeeklyCap", reloaded.LastBlockedBy);
    }

    [Fact]
    public async Task ContactInCallFissata_JobBlocked_WithExplicitReason()
    {
        var contact = await SeedContactAsync();
        contact.SetStage(Stage.CallFissata);
        await SeedTemplateAsync();
        var job = SendJob.Create(contact.Id, "ricerca-01", DateTime.UtcNow.AddSeconds(-1));
        await _queue.EnqueueAsync(job);
        await _unitOfWork.SaveChangesAsync();

        await BuildWorker().ProcessQueueAsync(CancellationToken.None);

        var reloaded = await LoadJobAsync(job.Id);
        Assert.Equal(SendStatus.InCoda, reloaded.Status);
        Assert.Equal("ExclusionStage", reloaded.LastBlockedBy);
    }

    [Fact]
    public async Task EmailStatusDaReperire_JobFails_WithExplicitReason_NoSendAttempted()
    {
        var contact = await SeedContactAsync(emailStatus: EmailStatus.DaReperire);
        await SeedTemplateAsync();
        var job = SendJob.Create(contact.Id, "ricerca-01", DateTime.UtcNow.AddSeconds(-1));
        await _queue.EnqueueAsync(job);
        await _unitOfWork.SaveChangesAsync();

        await BuildWorker().ProcessQueueAsync(CancellationToken.None);

        var reloaded = await LoadJobAsync(job.Id);
        Assert.Equal(SendStatus.Fallita, reloaded.Status);
        Assert.Contains("DaReperire", reloaded.Error);
        Assert.Null(reloaded.LastBlockedBy); // Terminal: non un blocco temporaneo, MarkFailed non MarkBlocked.
    }

    [Fact]
    public async Task RenderedBodyContainsForbiddenPhrase_JobBlocked_EscalationOpened()
    {
        var phraseRepository = new ForbiddenPhraseRepository(_dbContext);
        var escalationRepository = new EscalationRepository(_dbContext);
        await phraseRepository.AddAsync(ForbiddenPhrase.Create(
            "è ancora manuale o l'avete già automatizzata?", "chiude la conversazione", "Alessandro"));
        await _unitOfWork.SaveChangesAsync();

        var contact = await SeedContactAsync();
        var template = EmailTemplate.Create(
            "template-vietato",
            "Domanda per {{Company}}",
            "<p>{{Saluto}}, è ancora manuale o l'avete già automatizzata?</p>",
            "decisori",
            TemplateVariant.Vertici);
        await _templateRepository.AddAsync(template);
        await _unitOfWork.SaveChangesAsync();

        var job = SendJob.Create(contact.Id, "template-vietato", DateTime.UtcNow.AddSeconds(-1));
        await _queue.EnqueueAsync(job);
        await _unitOfWork.SaveChangesAsync();

        await BuildWorker().ProcessQueueAsync(CancellationToken.None);

        var reloaded = await LoadJobAsync(job.Id);
        Assert.Equal(SendStatus.InCoda, reloaded.Status);
        Assert.Equal("ForbiddenPhrase", reloaded.LastBlockedBy);

        var escalations = await escalationRepository.GetOpenAsync();
        Assert.Contains(escalations, e => e.ContactId == contact.Id && e.Question.Contains("frase vietata"));
    }

    private OutboundMailWorker BuildWorker()
    {
        var services = new ServiceCollection();
        services.AddDbContext<CrmDbContext>(o => o.UseSqlite(_connection));
        services.AddCrmRepositories();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.Configure<SmtpOptions>(o => { });
        services.Configure<ImapOptions>(o => { });
        services.AddScoped<SmtpMailer>();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));

        var provider = services.BuildServiceProvider();

        var workerOptions = Options.Create(new OutboundWorkerOptions
        {
            DryRun = true,
            DailyCap = 25,
            MinDelayMs = 10,
            MaxDelayMs = 20,
            TickIntervalSeconds = 300,
            LogoPath = null,
            QuietHoursStart = 0,
            QuietHoursEnd = 24,
            SendOnWeekends = true
        });

        return new OutboundMailWorker(provider.GetRequiredService<IServiceScopeFactory>(), workerOptions, provider.GetRequiredService<ILogger<OutboundMailWorker>>());
    }

    private async Task<SendJob> LoadJobAsync(Guid jobId)
    {
        _dbContext.ChangeTracker.Clear();
        return await _dbContext.SendJobs.SingleAsync(j => j.Id == jobId);
    }

    private async Task<Contact> SeedContactAsync(string email = "tommaso.verdini@example-test.invalid", EmailStatus emailStatus = EmailStatus.Verificata)
    {
        var contact = Contact.Create("Alfafinance", "Tommaso Verdini", "Responsabile AML e Compliance", "factoring", ContactSource.LinkedIn);
        contact.UpdateEmail(email, EmailSource.Manuale);
        contact.SetEmailStatus(emailStatus);
        await _contactRepository.AddAsync(contact);
        await _unitOfWork.SaveChangesAsync();
        return contact;
    }

    private async Task SeedTemplateAsync()
    {
        var template = EmailTemplate.Create(
            "ricerca-01",
            "Una domanda per {{Company}}",
            "<p>{{Saluto}}</p><p>Scrivo a {{FullName}}.</p>",
            "decisori",
            TemplateVariant.Vertici);
        await _templateRepository.AddAsync(template);
        await _unitOfWork.SaveChangesAsync();
    }
}
