using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Guardrails;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Persistence;

public class StatsServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private StatsService _service = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _service = new StatsService(_dbContext, new GuardrailEvaluator(_dbContext, new PlaybookRepository(_dbContext)));
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task GetStatsAsync_ContactsWithEmailNeverSent_UsesSameRuleAsDaScrivereSavedFilter()
    {
        // Da scrivere: email valida, nessun invio, nessun SendJob InCoda, stage lavorabile.
        var toWrite = Contact.Create("Deltafin", "Fabio Conti", "VP", "credito", ContactSource.RicercaMail);
        toWrite.UpdateEmail("fabio.conti@deltafin.example", EmailSource.PatternDedotto); // -> Probabile

        // Escluso: SendJob già InCoda per questo contatto.
        var queued = Contact.Create("Zetacredit", "Tessa Moretti", "Presidente", "credito", ContactSource.RicercaMail);
        queued.UpdateEmail("tessa.moretti@zetacredit.example", EmailSource.PatternDedotto);

        // Escluso: EmailInviata già registrata (il Worker ha già scritto).
        var alreadySent = Contact.Create("Alfafinance", "Tommaso Verdini", "Compliance", "factoring", ContactSource.LinkedIn);
        alreadySent.UpdateEmail("tommaso@alfafinance-test.invalid", EmailSource.PatternDedotto);
        alreadySent.MarkEmailSent("ricerca-01");

        // Escluso: Stage Risposto (già scritto, ha risposto).
        var replied = Contact.Create("Kappassicura", "Vincenzo Marchetti", "CEO", "insurtech", ContactSource.LinkedIn);
        replied.UpdateEmail("vincenzo@kappassicura-test.invalid", EmailSource.PatternDedotto);
        replied.RecordReply("Interessante", ActivityOutcome.Positiva);

        // Escluso: NonInTarget.
        var nonInTarget = Contact.Create("Betacredit", "Giulio Marini", "Direttore", "factoring", ContactSource.LinkedIn);
        nonInTarget.UpdateEmail("giulio@betacredit-test.invalid", EmailSource.PatternDedotto);
        nonInTarget.SetStage(Stage.NonInTarget);

        // Escluso: EmailStatus Bounced (non Verificata/Probabile).
        var bounced = Contact.Create("Omegafin", "Elena Bianchi", "Ruolo", "factoring", ContactSource.LinkedIn);
        bounced.UpdateEmail("elena@omegafin-test.invalid", EmailSource.PatternDedotto);
        bounced.SetEmailStatus(EmailStatus.Bounced);

        _dbContext.Contacts.AddRange(toWrite, queued, alreadySent, replied, nonInTarget, bounced);
        await _dbContext.SaveChangesAsync();

        _dbContext.SendJobs.Add(SendJob.Create(queued.Id, "ricerca-01"));
        await _dbContext.SaveChangesAsync();

        var stats = await _service.GetStatsAsync();

        Assert.Equal(1, stats.ContactsWithEmailNeverSent);
    }

    [Fact]
    public async Task GetStatsAsync_QuarantinedDomains_ListsDomainOverThreshold()
    {
        const string domain = "stats-quarantine-test.invalid";
        for (var i = 0; i < 3; i++)
        {
            var contact = Contact.Create("TestCo", $"Persona {i}", "Ruolo", "segmento", ContactSource.RicercaMail);
            contact.UpdateEmail($"p{i}@{domain}", EmailSource.Manuale);
            contact.MarkBounced("550 5.1.1", BounceType.Hard);
            await _dbContext.Contacts.AddAsync(contact);
        }
        await _dbContext.SaveChangesAsync();

        var stats = await _service.GetStatsAsync();

        Assert.Contains(domain, stats.QuarantinedDomains);
    }
}
