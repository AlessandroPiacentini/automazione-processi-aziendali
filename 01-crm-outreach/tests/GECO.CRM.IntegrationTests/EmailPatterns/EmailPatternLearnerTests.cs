using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.EmailPatterns;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.EmailPatterns;

/// <summary>
/// T13.1 — il criterio di accettazione "test d'integrazione sui dati reali di produzione (in copia
/// locale)" non è eseguibile in questo ambiente: nessuna copia locale dei dati di produzione è
/// disponibile qui (mai stata fornita in nessuna sessione precedente) — dichiarato invece di ometterlo
/// silenziosamente. Questi test coprono lo stesso principio ("il learner non produce pattern spuri")
/// con dati sintetici equivalenti.
/// </summary>
public class EmailPatternLearnerTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private IContactRepository _contactRepository = null!;
    private IDomainEmailPatternRepository _patternRepository = null!;
    private IUnitOfWork _unitOfWork = null!;
    private EmailPatternLearner _learner = null!;
    private EmailDeducer _deducer = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        _contactRepository = new ContactRepository(_dbContext);
        _patternRepository = new DomainEmailPatternRepository(_dbContext);
        _unitOfWork = new UnitOfWork(_dbContext);
        _learner = new EmailPatternLearner(_dbContext, _patternRepository, _unitOfWork);
        _deducer = new EmailDeducer(_patternRepository);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task SeedConfirmedContactAsync(string fullName, string email, EmailStatus status = EmailStatus.Verificata)
    {
        var contact = Contact.Create("TestCo", fullName, "Ruolo", "segmento", ContactSource.RicercaMail);
        contact.UpdateEmail(email, EmailSource.Manuale);
        contact.SetEmailStatus(status);
        await _contactRepository.AddAsync(contact);
        await _unitOfWork.SaveChangesAsync();
    }

    [Fact]
    public async Task ThreeAgreeingConfirmedEmails_LearnsNomePuntoCognome_WithHighConfidence()
    {
        await SeedConfirmedContactAsync("Mario Rossi", "mario.rossi@example-test.invalid");
        await SeedConfirmedContactAsync("Luca Bianchi", "luca.bianchi@example-test.invalid");
        await SeedConfirmedContactAsync("Anna Verdi", "anna.verdi@example-test.invalid");

        await _learner.RunAsync();

        var pattern = await _patternRepository.GetByDomainAsync("example-test.invalid");
        Assert.NotNull(pattern);
        Assert.Equal(EmailPatternType.NomePuntoCognome, pattern!.Pattern);
        Assert.Equal(3, pattern.ConfirmedSamples);
        Assert.True(pattern.Confidence > 0.5);
    }

    [Fact]
    public async Task TwoDisagreeingConfirmedEmails_LearnsSconosciuto()
    {
        await SeedConfirmedContactAsync("Mario Rossi", "mario.rossi@example-test.invalid");
        await SeedConfirmedContactAsync("Luca Bianchi", "lbianchi@example-test.invalid"); // NCognome, non NomePuntoCognome

        await _learner.RunAsync();

        var pattern = await _patternRepository.GetByDomainAsync("example-test.invalid");
        Assert.NotNull(pattern);
        Assert.Equal(EmailPatternType.Sconosciuto, pattern!.Pattern);
    }

    [Fact]
    public async Task ProbableOrUnverifiedEmails_NeverContributeToThePattern()
    {
        await SeedConfirmedContactAsync("Mario Rossi", "mario.rossi@example-test.invalid");
        await SeedConfirmedContactAsync("Luca Bianchi", "luca.bianchi@example-test.invalid");
        // Email "Probabile" (mai confermata) con una forma diversa: non deve inquinare il consenso.
        await SeedConfirmedContactAsync("Anna Verdi", "averdi@example-test.invalid", EmailStatus.Probabile);

        await _learner.RunAsync();

        var pattern = await _patternRepository.GetByDomainAsync("example-test.invalid");
        Assert.NotNull(pattern);
        Assert.Equal(EmailPatternType.NomePuntoCognome, pattern!.Pattern);
        Assert.Equal(2, pattern.ConfirmedSamples); // solo le 2 confermate, non 3
    }

    [Fact]
    public async Task ConsegnataStatus_AlsoCountsAsConfirmed()
    {
        await SeedConfirmedContactAsync("Mario Rossi", "mario.rossi@example-test.invalid", EmailStatus.Verificata);
        await SeedConfirmedContactAsync("Luca Bianchi", "luca.bianchi@example-test.invalid", EmailStatus.Consegnata);

        await _learner.RunAsync();

        var pattern = await _patternRepository.GetByDomainAsync("example-test.invalid");
        Assert.NotNull(pattern);
        Assert.Equal(EmailPatternType.NomePuntoCognome, pattern!.Pattern);
    }

    [Fact]
    public async Task RunTwice_UpdatesInPlace_DoesNotDuplicateRow()
    {
        await SeedConfirmedContactAsync("Mario Rossi", "mario.rossi@example-test.invalid");
        await SeedConfirmedContactAsync("Luca Bianchi", "luca.bianchi@example-test.invalid");

        await _learner.RunAsync();
        await SeedConfirmedContactAsync("Anna Verdi", "anna.verdi@example-test.invalid");
        await _learner.RunAsync();

        var all = await _patternRepository.GetAllAsync();
        var forDomain = Assert.Single(all, p => p.Domain == "example-test.invalid");
        Assert.Equal(3, forDomain.ConfirmedSamples);
    }

    [Fact]
    public async Task Deducer_KnownPatternWithEnoughSamples_ReturnsProbableEmail()
    {
        await SeedConfirmedContactAsync("Mario Rossi", "mario.rossi@example-test.invalid");
        await SeedConfirmedContactAsync("Luca Bianchi", "luca.bianchi@example-test.invalid");
        await _learner.RunAsync();

        var (email, status) = await _deducer.DeduceAsync("Nicolò D'Angelo", "example-test.invalid");

        Assert.Equal("nicolo.dangelo@example-test.invalid", email);
        Assert.Equal(EmailStatus.Probabile, status);
    }

    [Fact]
    public async Task Deducer_UnknownDomain_DoesNotDeduce_ReturnsDaReperire()
    {
        var (email, status) = await _deducer.DeduceAsync("Mario Rossi", "mai-visto.invalid");

        Assert.Null(email);
        Assert.Equal(EmailStatus.DaReperire, status);
    }

    [Fact]
    public async Task Deducer_SconosciutoPattern_DoesNotDeduce_ReturnsDaReperire()
    {
        await SeedConfirmedContactAsync("Mario Rossi", "mario.rossi@example-test.invalid");
        await SeedConfirmedContactAsync("Luca Bianchi", "lbianchi@example-test.invalid"); // discordante → Sconosciuto
        await _learner.RunAsync();

        var (email, status) = await _deducer.DeduceAsync("Anna Verdi", "example-test.invalid");

        Assert.Null(email);
        Assert.Equal(EmailStatus.DaReperire, status);
    }
}
