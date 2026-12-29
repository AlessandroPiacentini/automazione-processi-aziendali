using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Experiments;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Experiments;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Experiments;

/// <summary>
/// T16.1 punto 5 — "i contatori sono una cache di lettura: la verità resta nelle Activity". Simula
/// gli incrementi che il Worker/l'ingest inbound faranno a runtime (non ancora cablati — arrivano con
/// T16.2, quando il motore di invio comincia davvero a scegliere un braccio) e verifica che coincidano
/// con un ricalcolo puro dalle Activity reali sul DB.
/// </summary>
public class MessageTemplateVersionCounterConsistencyTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private IContactRepository _contactRepository = null!;
    private IMessageTemplateVersionRepository _versionRepository = null!;
    private IUnitOfWork _unitOfWork = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        _contactRepository = new ContactRepository(_dbContext);
        _versionRepository = new MessageTemplateVersionRepository(_dbContext);
        _unitOfWork = new UnitOfWork(_dbContext);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task DenormalizedCounters_MatchRecalculationFromActivities()
    {
        var version = MessageTemplateVersion.Create(null, "ricerca-01", 1, "champion", "Oggetto", "<p>Corpo</p>", null, "Versione iniziale");
        await _versionRepository.AddAsync(version);
        await _unitOfWork.SaveChangesAsync();

        // 3 contatti: 1 invio senza risposta, 1 invio con risposta positiva, 1 invio con risposta neutra.
        var noReply = Contact.Create("Azienda A", "Mario Rossi", "Ruolo", "seg", ContactSource.RicercaMail);
        await _contactRepository.AddAsync(noReply);
        var positiveReply = Contact.Create("Azienda B", "Luca Bianchi", "Ruolo", "seg", ContactSource.RicercaMail);
        await _contactRepository.AddAsync(positiveReply);
        var neutralReply = Contact.Create("Azienda C", "Anna Verdi", "Ruolo", "seg", ContactSource.RicercaMail);
        await _contactRepository.AddAsync(neutralReply);
        await _unitOfWork.SaveChangesAsync();

        noReply.MarkEmailSent("ricerca-01", messageTemplateVersionId: version.Id);
        version.IncrementSends();

        positiveReply.MarkEmailSent("ricerca-01", messageTemplateVersionId: version.Id);
        version.IncrementSends();
        positiveReply.RecordReply("Interessante, ditemi di più", ActivityOutcome.Positiva);
        version.RecordReply(positive: true);

        neutralReply.MarkEmailSent("ricerca-01", messageTemplateVersionId: version.Id);
        version.IncrementSends();
        neutralReply.RecordReply("Chi siete?", ActivityOutcome.Neutra);
        version.RecordReply(positive: false);

        await _unitOfWork.SaveChangesAsync();

        var reloadedVersion = await _versionRepository.GetByIdAsync(version.Id);
        var allActivities = await _dbContext.Activities.AsNoTracking().ToListAsync();
        var (recalculatedSends, recalculatedReplies, recalculatedPositive) = MessageTemplateVersionCounters.Recalculate(version.Id, allActivities);

        Assert.Equal(3, reloadedVersion!.SendsCount);
        Assert.Equal(2, reloadedVersion.RepliesCount);
        Assert.Equal(1, reloadedVersion.PositiveRepliesCount);

        Assert.Equal(reloadedVersion.SendsCount, recalculatedSends);
        Assert.Equal(reloadedVersion.RepliesCount, recalculatedReplies);
        Assert.Equal(reloadedVersion.PositiveRepliesCount, recalculatedPositive);
    }
}
