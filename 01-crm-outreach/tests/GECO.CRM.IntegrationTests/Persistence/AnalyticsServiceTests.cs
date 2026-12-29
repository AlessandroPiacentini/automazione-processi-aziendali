using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Persistence;

public class AnalyticsServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private AnalyticsService _service = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _service = new AnalyticsService(_dbContext);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task GetAnalyticsAsync_ComputesDmFunnel_CountingDistinctContacts()
    {
        var replied = Contact.Create("Banca Esempio", "Marco Fontana", "CFO", "credito", ContactSource.LinkedIn);
        replied.RegisterDmSent("Ciao Marco");
        replied.RegisterDmReply("Interessante, sentiamoci", ActivityOutcome.Positiva);
        var noReply = Contact.Create("Gammafin", "Elena Neri", "CFO", "credito", ContactSource.LinkedIn);
        noReply.RegisterDmSent("Ciao Elena");
        _dbContext.Contacts.AddRange(replied, noReply);
        await _dbContext.SaveChangesAsync();

        var result = await _service.GetAnalyticsAsync();

        Assert.Equal(2, result.DmFunnel.Sent);
        Assert.Equal(1, result.DmFunnel.Replies);
        Assert.Equal(1, result.DmFunnel.Positive);
    }

    [Fact]
    public async Task GetAnalyticsAsync_ComputesMailFunnel_SentIsEventCount_ContactsReachedIsDistinct()
    {
        var contact = Contact.Create("Deltafin", "Fabio Conti", "VP", "credito", ContactSource.RicercaMail);
        contact.MarkEmailSent("ricerca-01");
        contact.MarkEmailSent("follow-up"); // stesso contatto, 2 invii
        _dbContext.Contacts.Add(contact);
        await _dbContext.SaveChangesAsync();

        var result = await _service.GetAnalyticsAsync();

        Assert.Equal(2, result.MailFunnel.Sent);
        Assert.Equal(1, result.MailFunnel.ContactsReached);
    }

    [Fact]
    public async Task GetAnalyticsAsync_AttributesReplyAndCallToLastTemplateBeforeThem()
    {
        var contact = Contact.Create("Zetacredit", "Tessa Moretti", "Presidente", "credito", ContactSource.RicercaMail);
        _dbContext.Contacts.Add(contact);
        _dbContext.Activities.Add(Activity.Create(contact.Id, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker, "invio", new DateTime(2026, 7, 1, 9, 0, 0, DateTimeKind.Utc), templateKey: "ricerca-01"));
        _dbContext.Activities.Add(Activity.Create(contact.Id, ActivityType.EmailRisposta, ActivityChannel.Email, ActivityActor.Worker, "Interessati, fissiamo una call", new DateTime(2026, 7, 5, 9, 0, 0, DateTimeKind.Utc), outcome: ActivityOutcome.Positiva));
        _dbContext.Activities.Add(Activity.Create(contact.Id, ActivityType.CallFissata, ActivityChannel.Manuale, ActivityActor.Utente, null, new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc)));
        await _dbContext.SaveChangesAsync();

        var result = await _service.GetAnalyticsAsync();

        var template = Assert.Single(result.ByTemplate);
        Assert.Equal("ricerca-01", template.TemplateKey);
        Assert.Equal(1, template.Sent);
        Assert.Equal(1, template.Replies);
        Assert.Equal(1, template.Positive);
        Assert.Equal(1, template.Calls);
        Assert.Equal(1.0, template.ResponseRate);
        Assert.Equal(1, result.MailFunnel.Calls);
        Assert.Equal(0, result.DmFunnel.Calls);
    }

    [Fact]
    public async Task GetAnalyticsAsync_FallsBackToContactTemplateVariant_WhenNoEmailInviataWithTemplateKeyTracked()
    {
        // Caso reale trovato in produzione: storico importato con una EmailRisposta ma senza una
        // EmailInviata corrispondente in timeline (nessuno storico invii importato per quel contatto)
        // — senza il fallback a TemplateVariant, "rendimento per template" resta vuoto anche se il
        // funnel mail conta correttamente le risposte.
        var contact = Contact.Create("Continuafin", "Liborio Serra", "AD", "factoring", ContactSource.LinkedIn);
        contact.TemplateVariant = "vertici";
        _dbContext.Contacts.Add(contact);
        _dbContext.Activities.Add(Activity.Create(contact.Id, ActivityType.EmailRisposta, ActivityChannel.Email, ActivityActor.Worker, "Interessante, richiamami", new DateTime(2026, 7, 5, 9, 0, 0, DateTimeKind.Utc), outcome: ActivityOutcome.Positiva));
        await _dbContext.SaveChangesAsync();

        var result = await _service.GetAnalyticsAsync();

        var template = Assert.Single(result.ByTemplate);
        Assert.Equal("vertici", template.TemplateKey);
        Assert.Equal(1, template.Replies);
        Assert.Equal(1, template.Positive);
    }

    [Fact]
    public async Task GetAnalyticsAsync_AttributesCallToDmChannel_WhenLastReplyWasDm()
    {
        var contact = Contact.Create("Kappassicura", "Vincenzo Marchetti", "CEO", "insurtech", ContactSource.LinkedIn);
        _dbContext.Contacts.Add(contact);
        _dbContext.Activities.Add(Activity.Create(contact.Id, ActivityType.DmRisposta, ActivityChannel.LinkedIn, ActivityActor.Utente, "Sì, chiamami", new DateTime(2026, 7, 1, 9, 0, 0, DateTimeKind.Utc), outcome: ActivityOutcome.Positiva));
        _dbContext.Activities.Add(Activity.Create(contact.Id, ActivityType.CallFissata, ActivityChannel.Manuale, ActivityActor.Utente, null, new DateTime(2026, 7, 2, 9, 0, 0, DateTimeKind.Utc)));
        await _dbContext.SaveChangesAsync();

        var result = await _service.GetAnalyticsAsync();

        Assert.Equal(1, result.DmFunnel.Calls);
        Assert.Equal(0, result.MailFunnel.Calls);
    }

    [Fact]
    public async Task GetAnalyticsAsync_FiltersBySegment()
    {
        var factoring = Contact.Create("Alfafinance", "Tommaso Verdini", "Compliance", "factoring", ContactSource.LinkedIn);
        factoring.RegisterDmSent("Ciao");
        var credito = Contact.Create("Deltafin", "Fabio Conti", "VP", "credito", ContactSource.RicercaMail);
        credito.RegisterDmSent("Ciao");
        _dbContext.Contacts.AddRange(factoring, credito);
        await _dbContext.SaveChangesAsync();

        var result = await _service.GetAnalyticsAsync(segment: "factoring");

        Assert.Equal(1, result.DmFunnel.Sent);
    }

    [Fact]
    public async Task GetAnalyticsAsync_SeparatesReferralFromPositive_OnDmFunnel()
    {
        var referral = Contact.Create("Banca Esempio", "Marco Fontana", "CFO", "credito", ContactSource.LinkedIn);
        referral.RegisterDmSent("Ciao Marco");
        referral.RegisterDmReply("Non fa per me ma conosco chi potrebbe interessare", ActivityOutcome.Referral);
        var positive = Contact.Create("Gammafin", "Elena Neri", "CFO", "credito", ContactSource.LinkedIn);
        positive.RegisterDmSent("Ciao Elena");
        positive.RegisterDmReply("Interessante, sentiamoci", ActivityOutcome.Positiva);
        _dbContext.Contacts.AddRange(referral, positive);
        await _dbContext.SaveChangesAsync();

        var result = await _service.GetAnalyticsAsync();

        Assert.Equal(1, result.DmFunnel.Positive);
        Assert.Equal(1, result.DmFunnel.Referrals);
        Assert.Equal(2, result.DmFunnel.Replies); // Replies (contatti distinti con risposta) non cambia
    }

    [Fact]
    public async Task GetAnalyticsAsync_SeparatesReferralFromPositive_OnMailFunnelAndByTemplate()
    {
        var referral = Contact.Create("Deltafin", "Fabio Conti", "VP", "credito", ContactSource.RicercaMail);
        _dbContext.Contacts.Add(referral);
        _dbContext.Activities.Add(Activity.Create(referral.Id, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker, "invio", new DateTime(2026, 7, 1, 9, 0, 0, DateTimeKind.Utc), templateKey: "ricerca-01"));
        _dbContext.Activities.Add(Activity.Create(referral.Id, ActivityType.EmailRisposta, ActivityChannel.Email, ActivityActor.Worker, "Segnalo un collega interessato", new DateTime(2026, 7, 5, 9, 0, 0, DateTimeKind.Utc), outcome: ActivityOutcome.Referral));
        await _dbContext.SaveChangesAsync();

        var result = await _service.GetAnalyticsAsync();

        Assert.Equal(0, result.MailFunnel.Positive);
        Assert.Equal(1, result.MailFunnel.Referrals);
        Assert.Equal(1, result.MailFunnel.Replies);

        var template = Assert.Single(result.ByTemplate);
        Assert.Equal(0, template.Positive);
        Assert.Equal(1, template.Referrals);
    }

    [Fact]
    public async Task GetAnalyticsAsync_FiltersByTimeWindow()
    {
        var contact = Contact.Create("Betacredit", "Giulio Marini", "Direttore", "factoring", ContactSource.LinkedIn);
        _dbContext.Contacts.Add(contact);
        _dbContext.Activities.Add(Activity.Create(contact.Id, ActivityType.DmInviato, ActivityChannel.LinkedIn, ActivityActor.Utente, "vecchio", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
        await _dbContext.SaveChangesAsync();

        var result = await _service.GetAnalyticsAsync(from: new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(0, result.DmFunnel.Sent);
    }
}
