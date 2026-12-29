using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Seeding;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace GECO.CRM.IntegrationTests.Seeding;

public class ContactDeduplicationServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private ContactDeduplicationService _service = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _service = new ContactDeduplicationService(_dbContext, NullLogger<ContactDeduplicationService>.Instance);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task RunAsync_MergesDuplicatesByNameAndCompany_KeepingTheOneWithBetterEmail()
    {
        // Caso reale: "Nicola Torre" — 2 righe, una senza email (DaReperire) e una con email verificata.
        var withoutEmail = Contact.Create("Betacredit", "Nicola Torre", "CFO", "factoring", ContactSource.LinkedIn);
        var withEmail = Contact.Create("Betacredit", "Nicola Torre", "CFO", "factoring", ContactSource.RicercaMail);
        withEmail.UpdateEmail("nicola.torre@betacredit.example", EmailSource.HaRisposto);
        withEmail.SetEmailStatus(EmailStatus.Verificata);
        _dbContext.Contacts.AddRange(withoutEmail, withEmail);
        await _dbContext.SaveChangesAsync();

        var result = await _service.RunAsync();

        Assert.Equal(1, result.GroupsMerged);
        Assert.Equal(1, result.ContactsRemoved);
        var remaining = await _dbContext.Contacts.ToListAsync();
        var survivor = Assert.Single(remaining);
        Assert.Equal(withEmail.Id, survivor.Id);
        Assert.Equal("nicola.torre@betacredit.example", survivor.Email);
    }

    [Fact]
    public async Task RunAsync_ReassignsActivitiesFromMergedContact_ToSurvivor()
    {
        var loser = Contact.Create("Betacredit", "Nicola Torre", "CFO", "factoring", ContactSource.LinkedIn);
        loser.AddNote("Nota storica sul duplicato", ActivityActor.Utente);
        var winner = Contact.Create("Betacredit", "Nicola Torre", "CFO", "factoring", ContactSource.RicercaMail);
        winner.UpdateEmail("nicola.torre@betacredit.example", EmailSource.HaRisposto);
        winner.SetEmailStatus(EmailStatus.Verificata);
        _dbContext.Contacts.AddRange(loser, winner);
        await _dbContext.SaveChangesAsync();

        await _service.RunAsync();

        var survivorActivities = await _dbContext.Activities.Where(a => a.ContactId == winner.Id).ToListAsync();
        Assert.Contains(survivorActivities, a => a.Text == "Nota storica sul duplicato");
    }

    [Fact]
    public async Task RunAsync_MergesDuplicatesBySameEmail_EvenWithDifferentCompanyCasing()
    {
        var a = Contact.Create("Gammafin", "Serena Costa", "Direttrice", "credito", ContactSource.LinkedIn);
        a.UpdateEmail("serena.costa@gammafin.example", EmailSource.InfoContattoLinkedIn);
        a.SetEmailStatus(EmailStatus.Consegnata);
        var b = Contact.Create("COMPASS SPA", "Serena Costa", "Direttrice", "credito", ContactSource.RicercaMail);
        b.UpdateEmail("SERENA.COSTA@gammafin.example", EmailSource.PatternDedotto);
        b.SetEmailStatus(EmailStatus.Verificata);
        _dbContext.Contacts.AddRange(a, b);
        await _dbContext.SaveChangesAsync();

        var result = await _service.RunAsync();

        Assert.Equal(1, result.ContactsRemoved);
        var survivor = Assert.Single(await _dbContext.Contacts.ToListAsync());
        Assert.Equal(b.Id, survivor.Id); // Verificata batte Consegnata
    }

    [Fact]
    public async Task RunAsync_DoesNotMergeDifferentPeople_SharingAPlaceholderEmailText()
    {
        // Incidente reale: due persone diverse con Email="da verificare" (segnaposto letterale del
        // seed, non un'email vera) sono state fuse per errore prima di questo fix.
        var a = Contact.Create("Studio Demo (Gruppo Demo)", "Claudio Riva", "Ruolo", "seg", ContactSource.RicercaMail);
        a.UpdateEmail("da verificare", EmailSource.Manuale);
        var b = Contact.Create("Contattofin", "Maria Greco", "Ruolo", "seg", ContactSource.RicercaMail);
        b.UpdateEmail("da verificare", EmailSource.Manuale);
        _dbContext.Contacts.AddRange(a, b);
        await _dbContext.SaveChangesAsync();

        var result = await _service.RunAsync();

        Assert.Equal(0, result.ContactsRemoved);
        Assert.Equal(2, await _dbContext.Contacts.CountAsync());
    }

    [Fact]
    public async Task RunAsync_DoesNotMergeSameName_WhenCompanyIsBlankOnBothSides()
    {
        var a = Contact.Create(null, "Mario Rossi", "Ruolo", "seg", ContactSource.RicercaMail);
        var b = Contact.Create(null, "Mario Rossi", "Altro ruolo", "seg", ContactSource.LinkedIn);
        _dbContext.Contacts.AddRange(a, b);
        await _dbContext.SaveChangesAsync();

        var result = await _service.RunAsync();

        Assert.Equal(0, result.ContactsRemoved);
        Assert.Equal(2, await _dbContext.Contacts.CountAsync());
    }

    [Fact]
    public async Task RunAsync_NoDuplicates_LeavesContactsUntouched()
    {
        _dbContext.Contacts.Add(Contact.Create("Deltafin", "Fabio Conti", "VP", "credito", ContactSource.RicercaMail));
        _dbContext.Contacts.Add(Contact.Create("Zetacredit", "Tessa Moretti", "Presidente", "credito", ContactSource.LinkedIn));
        await _dbContext.SaveChangesAsync();

        var result = await _service.RunAsync();

        Assert.Equal(0, result.ContactsRemoved);
        Assert.Equal(2, await _dbContext.Contacts.CountAsync());
    }

    [Fact]
    public async Task RunAsync_IsIdempotent_SecondRunFindsNothingToMerge()
    {
        var a = Contact.Create("Betacredit", "Nicola Torre", "CFO", "factoring", ContactSource.LinkedIn);
        var b = Contact.Create("Betacredit", "Nicola Torre", "CFO", "factoring", ContactSource.RicercaMail);
        b.UpdateEmail("nicola.torre@betacredit.example", EmailSource.HaRisposto);
        _dbContext.Contacts.AddRange(a, b);
        await _dbContext.SaveChangesAsync();

        await _service.RunAsync();
        var second = await _service.RunAsync();

        Assert.Equal(0, second.ContactsRemoved);
    }
}
