using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using GECO.CRM.Infrastructure.Seeding;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace GECO.CRM.IntegrationTests.Seeding;

public class DataImporterTests : IAsyncLifetime
{
    private const string SeedContactsJson = """
        {
          "schemaVersion": 1,
          "count": 4,
          "contacts": [
            {
              "company": "Alfafinance",
              "fullName": "Tommaso Verdini",
              "role": "Responsabile AML e Compliance",
              "email": "tommaso.verdini@alfafinance.example",
              "emailStatus": "Verificata",
              "emailSource": "InfoContattoLinkedIn",
              "source": "LinkedIn",
              "linkedInStatus": "Accettato",
              "dmSent": true,
              "dmSentDate": "2026-07-10T10:00:00Z",
              "stage": "Risposto",
              "templateVariant": "vertici",
              "notes": "Interessato, richiamare a settembre",
              "activities": [
                { "type": "EmailInviata", "channel": "Email", "actor": "Worker", "date": "2026-07-15T09:00:00Z", "text": "ricerca-01" },
                { "type": "Risposta", "channel": "Email", "actor": "Prospect", "date": "2026-07-25T10:00:00Z", "text": "Interessante, richiamami" }
              ]
            },
            {
              "company": "Betacredit",
              "fullName": "Giulio Marini",
              "role": "Direttore Amministrativo",
              "email": "giulio.marini@betacredit.example",
              "emailStatus": "Consegnata",
              "emailSource": "PatternDedotto",
              "source": "RicercaMail",
              "linkedInStatus": "InSospeso",
              "dmSent": false,
              "stage": "Contattato",
              "templateVariant": "operations",
              "activities": [
                { "type": "EmailInviata", "channel": "Email", "actor": "Sistema", "date": "2026-07-18T08:00:00Z", "text": "ricerca-01" }
              ]
            },
            {
              "company": "Deltafin",
              "fullName": "Fabio Conti",
              "role": "Vice Direttore Generale",
              "source": "RicercaMail",
              "linkedInStatus": "NonInviato",
              "dmSent": false,
              "stage": "Nuovo",
              "activities": []
            },
            {
              "company": "TestCo",
              "fullName": "Test Unknown",
              "email": "test.unknown@testco.example",
              "emailStatus": "ValoreInventato",
              "source": "LinkedIn",
              "linkedInStatus": "NonInviato",
              "dmSent": false,
              "stage": "StatoInventato",
              "activities": [
                { "type": "CallFissata", "channel": "Telefono", "actor": "Utente", "date": "2026-07-22T11:00:00Z", "text": "Call fissata per demo" }
              ]
            }
          ]
        }
        """;

    private const string SentLogCsv = """
        Email,TemplateFile,Status,SentAtUtc,Error
        tommaso.verdini@alfafinance.example,followup-02.html,Sent,2026-07-21T09:10:00.0000000Z,
        giulio.marini@betacredit.example,ricerca-01.html,Failed,2026-07-18T08:05:00.0000000Z,SMTP timeout
        sconosciuto@nonpresente.example,ricerca-01.html,Sent,2026-07-19T09:00:00.0000000Z,
        """;

    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private DataImporter _importer = null!;
    private string _seedDir = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        var contactRepository = new ContactRepository(_dbContext);
        var unitOfWork = new UnitOfWork(_dbContext);
        _importer = new DataImporter(_dbContext, contactRepository, unitOfWork, NullLogger<DataImporter>.Instance);

        _seedDir = Path.Combine(Path.GetTempPath(), "geco-crm-import-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_seedDir);
        await File.WriteAllTextAsync(Path.Combine(_seedDir, "seed-contacts.json"), SeedContactsJson);
        await File.WriteAllTextAsync(Path.Combine(_seedDir, "sent-log.csv"), SentLogCsv);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
        Directory.Delete(_seedDir, recursive: true);
    }

    [Fact]
    public async Task ImportAsync_CreatesContactsAndActivities_WithCorrectMapping()
    {
        var result = await _importer.ImportAsync(_seedDir);

        Assert.Equal(4, result.ContactsCreated);
        Assert.Equal(0, result.ContactsUpdated);
        Assert.Equal(0, result.ContactsSkipped);

        // JSON: 2 + notes(1) per Tommaso, 1 per Giulio, 0 per Fabio, 1 per Test Unknown = 5. Sent-log: 1 (Tommaso follow-up).
        Assert.Equal(6, result.ActivitiesInserted);
        Assert.Equal(0, result.ActivitiesSkippedDuplicate);

        Assert.Equal(2, result.SentLogRowsProcessed); // le due righe Status=Sent
        Assert.Equal(1, result.SentLogRowsSkippedNoMatch); // sconosciuto@nonpresente.example
        Assert.Equal(1, result.SentLogRowsSkippedNotSent); // riga Failed di Giulio

        Assert.Equal(4, await _dbContext.Contacts.CountAsync());
        Assert.Equal(6, await _dbContext.Activities.CountAsync());

        var tommaso = await _dbContext.Contacts
            .Include(c => c.Activities)
            .SingleAsync(c => c.Email == "tommaso.verdini@alfafinance.example");

        Assert.Equal(EmailStatus.Verificata, tommaso.EmailStatus);
        Assert.Equal(EmailSource.InfoContattoLinkedIn, tommaso.EmailSource);
        Assert.Equal(ContactSource.LinkedIn, tommaso.Source);
        Assert.Equal(LinkedInStatus.Accettato, tommaso.LinkedInStatus);
        Assert.True(tommaso.DmSent);
        Assert.Equal(Stage.Risposto, tommaso.Stage);
        Assert.Equal("vertici", tommaso.TemplateVariant);
        Assert.Equal(4, tommaso.Activities.Count); // EmailInviata + EmailRisposta(alias) + Nota(da notes) + EmailInviata(sent-log)
        Assert.Contains(tommaso.Activities, a => a.Type == ActivityType.EmailRisposta && a.Actor == ActivityActor.Utente); // "Risposta"->EmailRisposta, "Prospect"->Utente
        Assert.Contains(tommaso.Activities, a => a.Type == ActivityType.Nota && a.Text == "Interessato, richiamare a settembre");
        Assert.Contains(tommaso.Activities, a => a.Type == ActivityType.EmailInviata && a.Text == "followup-02.html" && a.Actor == ActivityActor.Worker);

        var giulio = await _dbContext.Contacts
            .Include(c => c.Activities)
            .SingleAsync(c => c.Email == "giulio.marini@betacredit.example");
        Assert.Single(giulio.Activities);
        Assert.Equal(ActivityActor.Worker, giulio.Activities.Single().Actor); // "Sistema" -> Worker

        var fabio = await _dbContext.Contacts.SingleAsync(c => c.FullName == "Fabio Conti" && c.Company == "Deltafin");
        Assert.Null(fabio.Email);
        Assert.Equal(EmailStatus.DaReperire, fabio.EmailStatus); // valore omesso -> default

        var unknown = await _dbContext.Contacts.SingleAsync(c => c.Email == "test.unknown@testco.example");
        Assert.Equal(EmailStatus.DaReperire, unknown.EmailStatus); // token sconosciuto -> default
        Assert.Equal(Stage.Nuovo, unknown.Stage); // token sconosciuto -> default
        var callActivity = await _dbContext.Activities.SingleAsync(a => a.ContactId == unknown.Id);
        Assert.Equal(ActivityChannel.Phone, callActivity.Channel); // "Telefono" -> Phone

        Assert.Contains(result.Warnings, w => w.Contains("ValoreInventato"));
        Assert.Contains(result.Warnings, w => w.Contains("StatoInventato"));
        Assert.Contains(result.Warnings, w => w.Contains("sconosciuto@nonpresente.example"));
    }

    [Fact]
    public async Task ImportAsync_IsIdempotent_RunningTwiceCreatesNoDuplicates()
    {
        var first = await _importer.ImportAsync(_seedDir);
        var contactsAfterFirst = await _dbContext.Contacts.CountAsync();
        var activitiesAfterFirst = await _dbContext.Activities.CountAsync();

        var second = await _importer.ImportAsync(_seedDir);

        Assert.Equal(0, second.ContactsCreated);
        Assert.Equal(4, second.ContactsUpdated);
        Assert.Equal(0, second.ActivitiesInserted);
        Assert.Equal(first.ActivitiesInserted, second.ActivitiesSkippedDuplicate);

        Assert.Equal(contactsAfterFirst, await _dbContext.Contacts.CountAsync());
        Assert.Equal(activitiesAfterFirst, await _dbContext.Activities.CountAsync());
        Assert.Equal(4, await _dbContext.Contacts.CountAsync());
        Assert.Equal(6, await _dbContext.Activities.CountAsync());
    }

    [Fact]
    public async Task ImportAsync_MissingFiles_ReturnsEmptyResultWithWarnings()
    {
        var emptyDir = Path.Combine(Path.GetTempPath(), "geco-crm-import-empty-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(emptyDir);
        try
        {
            var result = await _importer.ImportAsync(emptyDir);

            Assert.Equal(0, result.ContactsCreated);
            Assert.Equal(2, result.Warnings.Count); // file contatti mancante + sent-log mancante
        }
        finally
        {
            Directory.Delete(emptyDir, recursive: true);
        }
    }
}
