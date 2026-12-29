using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Persistence;

public class ContactRepositorySearchTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private ContactRepository _repository = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>()
            .UseSqlite(_connection)
            .Options;

        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _repository = new ContactRepository(_dbContext);

        await SeedAsync();
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task SeedAsync()
    {
        var contacts = new[]
        {
            Contact.Create("Alfafinance", "Tommaso Verdini", "Responsabile AML e Compliance", "factoring", ContactSource.LinkedIn),
            Contact.Create("Betacredit", "Giulio Marini", "Direttore Amministrativo", "factoring", ContactSource.LinkedIn),
            Contact.Create("Deltafin", "Fabio Conti", "Vice Direttore Generale", "credito", ContactSource.RicercaMail),
            Contact.Create("Zetacredit", "Tessa Moretti", "Presidente", "credito", ContactSource.RicercaMail),
            Contact.Create("Kappassicura Assicurazioni", "Vincenzo Marchetti", "CEO", "insurtech", ContactSource.LinkedIn, owner: "Marco")
        };

        contacts[0].MarkEmailSent("ricerca-01"); // Stage -> Contattato
        contacts[1].MarkEmailSent("ricerca-01"); // Stage -> Contattato
        contacts[1].RegisterLinkedInAccepted(); // LinkedInStatus: NonInviato -> InSospeso -> Accettato
        contacts[2].UpdateEmail("fabio.conti@deltafin.example", EmailSource.PatternDedotto); // EmailStatus -> Probabile
        // contacts[3] e [4] restano Stage=Nuovo, EmailStatus=DaReperire

        _dbContext.Contacts.AddRange(contacts);
        await _dbContext.SaveChangesAsync();
    }

    [Fact]
    public async Task SearchAsync_FiltersByStage()
    {
        var result = await _repository.SearchAsync(new ContactSearchQuery(Stage: Stage.Contattato));

        Assert.Equal(2, result.TotalCount);
        Assert.All(result.Items, c => Assert.Equal(Stage.Contattato, c.Stage));
    }

    [Fact]
    public async Task SearchAsync_FiltersBySegment()
    {
        var result = await _repository.SearchAsync(new ContactSearchQuery(Segment: "factoring"));

        Assert.Equal(2, result.TotalCount);
        Assert.All(result.Items, c => Assert.Equal("factoring", c.Segment));
    }

    [Fact]
    public async Task SearchAsync_FiltersByEmailStatus()
    {
        var result = await _repository.SearchAsync(new ContactSearchQuery(EmailStatus: EmailStatus.Probabile));

        var contact = Assert.Single(result.Items);
        Assert.Equal("Deltafin", contact.Company);
    }

    [Fact]
    public async Task SearchAsync_FiltersByHasEmailNeverSent()
    {
        var result = await _repository.SearchAsync(new ContactSearchQuery(HasEmailNeverSent: true));

        // Deltafin ha Email (via UpdateEmail) ma mai un'Activity EmailInviata: unico match.
        // Alfafinance/Betacredit hanno Email inviata (esclusi); Zetacredit/Kappassicura non hanno Email (esclusi).
        var contact = Assert.Single(result.Items);
        Assert.Equal("Deltafin", contact.Company);
    }

    [Fact]
    public async Task SearchAsync_SavedFilterDaScrivere_MatchesValidEmailNotYetSent()
    {
        var result = await _repository.SearchAsync(new ContactSearchQuery(SavedFilter: SavedContactFilter.DaScrivere));

        // Solo Deltafin ha EmailStatus Probabile (via UpdateEmail), nessuna EmailInviata, nessun
        // SendJob InCoda, Stage=Nuovo (lavorabile). Alfafinance/Betacredit hanno MarkEmailSent ma
        // EmailStatus resta DaReperire (MarkEmailSent non lo tocca) — escluse a prescindere.
        var contact = Assert.Single(result.Items);
        Assert.Equal("Deltafin", contact.Company);
    }

    [Fact]
    public async Task SearchAsync_SavedFilterDaScrivere_ExcludesContactWithSendJobInCoda()
    {
        var deltafin = await _dbContext.Contacts.SingleAsync(c => c.Company == "Deltafin");
        _dbContext.SendJobs.Add(SendJob.Create(deltafin.Id, "ricerca-01"));
        await _dbContext.SaveChangesAsync();

        var result = await _repository.SearchAsync(new ContactSearchQuery(SavedFilter: SavedContactFilter.DaScrivere));

        Assert.Empty(result.Items);
    }

    [Theory]
    [InlineData(Stage.Vinto)]
    [InlineData(Stage.Perso)]
    public async Task SearchAsync_SavedFilterDaScrivere_ExcludesClosedStages(Stage closedStage)
    {
        var deltafin = await _dbContext.Contacts.SingleAsync(c => c.Company == "Deltafin");
        deltafin.SetStage(closedStage);
        await _dbContext.SaveChangesAsync();

        var result = await _repository.SearchAsync(new ContactSearchQuery(SavedFilter: SavedContactFilter.DaScrivere));

        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task SearchAsync_FiltersByFreeText_MatchingCompanyOrFullName()
    {
        var result = await _repository.SearchAsync(new ContactSearchQuery(SearchText: "credi"));

        Assert.Equal(2, result.TotalCount); // Alfafinance no, Betacredit + Zetacredit si
        Assert.Contains(result.Items, c => c.Company == "Betacredit");
        Assert.Contains(result.Items, c => c.Company == "Zetacredit");
    }

    [Fact]
    public async Task SearchAsync_FiltersByLinkedInStatus()
    {
        var result = await _repository.SearchAsync(new ContactSearchQuery(LinkedInStatus: LinkedInStatus.Accettato));

        var contact = Assert.Single(result.Items);
        Assert.Equal("Betacredit", contact.Company);
    }

    [Fact]
    public async Task SearchAsync_FiltersBySource()
    {
        var result = await _repository.SearchAsync(new ContactSearchQuery(Source: ContactSource.RicercaMail));

        Assert.Equal(2, result.TotalCount);
        Assert.All(result.Items, c => Assert.Equal(ContactSource.RicercaMail, c.Source));
    }

    [Fact]
    public async Task SearchAsync_FiltersByOwner()
    {
        var result = await _repository.SearchAsync(new ContactSearchQuery(Owner: "Marco"));

        var contact = Assert.Single(result.Items);
        Assert.Equal("Kappassicura Assicurazioni", contact.Company);
    }

    [Fact]
    public async Task SearchAsync_DefaultOrder_PrioritizesRispostoOverAccettatoOverContattatoOverNuovo()
    {
        var result = await _repository.SearchAsync(new ContactSearchQuery(PageSize: 200));

        // Seed: contacts[3]/[4]=Nuovo, [0]/[1]=Contattato, nessuno Accettato/Risposto — verifica comunque
        // che Contattato preceda Nuovo nell'ordine di default (priorità operativa, §7.2 spec refactoring).
        var stages = result.Items.Select(c => c.Stage).ToList();
        var lastContattato = stages.LastIndexOf(Stage.Contattato);
        var firstNuovo = stages.IndexOf(Stage.Nuovo);
        Assert.True(lastContattato < firstNuovo);
    }

    [Fact]
    public async Task SearchAsync_CombinesFilters()
    {
        var result = await _repository.SearchAsync(new ContactSearchQuery(Stage: Stage.Contattato, Segment: "factoring"));

        Assert.Equal(2, result.TotalCount);
    }

    [Fact]
    public async Task SearchAsync_PaginatesAndReportsTotalCountAcrossAllPages()
    {
        var firstPage = await _repository.SearchAsync(new ContactSearchQuery(Page: 1, PageSize: 2));
        var secondPage = await _repository.SearchAsync(new ContactSearchQuery(Page: 2, PageSize: 2));
        var thirdPage = await _repository.SearchAsync(new ContactSearchQuery(Page: 3, PageSize: 2));

        Assert.Equal(2, firstPage.Items.Count);
        Assert.Equal(2, secondPage.Items.Count);
        Assert.Single(thirdPage.Items);
        Assert.Equal(5, firstPage.TotalCount);
        Assert.Equal(5, secondPage.TotalCount);
        Assert.Equal(5, thirdPage.TotalCount);

        var allIds = firstPage.Items.Concat(secondPage.Items).Concat(thirdPage.Items).Select(c => c.Id).ToList();
        Assert.Equal(5, allIds.Distinct().Count()); // nessuna pagina si sovrappone
    }
}
