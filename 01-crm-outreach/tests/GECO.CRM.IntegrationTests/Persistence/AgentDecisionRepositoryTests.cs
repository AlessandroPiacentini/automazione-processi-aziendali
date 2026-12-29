using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Persistence;

public class AgentDecisionRepositoryTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private AgentDecisionRepository _repository = null!;
    private AgentRunRepository _runRepository = null!;
    private AgentRun _run = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _repository = new AgentDecisionRepository(_dbContext);
        _runRepository = new AgentRunRepository(_dbContext);

        _run = AgentRun.Create("Sourcing", AgentRole.Sourcer, "manual:Alessandro");
        await _runRepository.AddAsync(_run);
        await _dbContext.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    /// <summary>
    /// Una nuova istanza di DbContext sulla stessa connessione — come nel Worker reale, dove ogni
    /// unità di lavoro concorrente prende il proprio scope. Il riuso della stessa SqliteConnection tra
    /// istanze concorrenti è sicuro qui solo perché AppendAsync serializza l'intera sezione critica
    /// (lettura tip + insert) con il proprio SemaphoreSlim statico: a un dato istante un solo
    /// DbContext sta davvero eseguendo comandi sulla connessione condivisa.
    /// </summary>
    private CrmDbContext NewDbContext()
    {
        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        return new CrmDbContext(options);
    }

    private static PendingAgentDecision BuildPending(Guid runId, int sequenceNumber) => new(
        runId, sequenceNumber, DecisionType.ScoreCompany, $"Azienda:{Guid.NewGuid()}", "80", "Applied",
        $"motivo #{sequenceNumber}", 0.7, "cqs@1");

    [Fact]
    public async Task AppendAsync_OneHundredDecisionsInSequence_ChainIsValid()
    {
        for (var i = 1; i <= 100; i++)
        {
            await _repository.AppendAsync(BuildPending(_run.Id, i));
        }

        var verification = await _repository.VerifyChainAsync();

        Assert.True(verification.Ok);
        Assert.Null(verification.FirstBrokenId);
        Assert.Equal(100, verification.CheckedCount);
    }

    [Fact]
    public async Task AppendAsync_FirstDecision_HasEmptyPrevHash()
    {
        var decision = await _repository.AppendAsync(BuildPending(_run.Id, 1));

        Assert.Equal(string.Empty, decision.PrevHash);
    }

    [Fact]
    public async Task AppendAsync_SecondDecision_PrevHashMatchesFirstHash()
    {
        var first = await _repository.AppendAsync(BuildPending(_run.Id, 1));
        var second = await _repository.AppendAsync(BuildPending(_run.Id, 2));

        Assert.Equal(first.Hash, second.PrevHash);
    }

    [Fact]
    public async Task VerifyChainAsync_TamperedRow_DetectsFirstBrokenRecord()
    {
        var first = await _repository.AppendAsync(BuildPending(_run.Id, 1));
        await _repository.AppendAsync(BuildPending(_run.Id, 2));
        await _repository.AppendAsync(BuildPending(_run.Id, 3));

        // Manomissione diretta via SQL: nessun percorso di dominio consente questo update.
        await _dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE AgentDecisions SET Reasoning = 'manomesso' WHERE Id = {first.Id}");

        var verification = await _repository.VerifyChainAsync();

        Assert.False(verification.Ok);
        Assert.Equal(first.Id, verification.FirstBrokenId);
    }

    [Fact]
    public async Task VerifyChainAsync_EmptyChain_IsOk()
    {
        var verification = await _repository.VerifyChainAsync();

        Assert.True(verification.Ok);
        Assert.Equal(0, verification.CheckedCount);
    }

    [Fact]
    public async Task AppendAsync_TwentyConcurrentAppends_ProduceIntactChainWithNoDuplicatePrevHash()
    {
        var tasks = Enumerable.Range(1, 20).Select(async i =>
        {
            await using var dbContext = NewDbContext();
            var repository = new AgentDecisionRepository(dbContext);
            return await repository.AppendAsync(BuildPending(_run.Id, i));
        });

        var results = await Task.WhenAll(tasks);

        Assert.Equal(20, results.Length);
        Assert.Equal(20, results.Select(d => d.Id).Distinct().Count());
        Assert.Equal(20, results.Select(d => d.PrevHash).Distinct().Count());

        var verification = await _repository.VerifyChainAsync();
        Assert.True(verification.Ok);
        Assert.Equal(20, verification.CheckedCount);
    }

    [Fact]
    public async Task GetByRunAsync_ReturnsOnlyThatRunsDecisions_OrderedBySequence()
    {
        var otherRun = AgentRun.Create("Enrichment", AgentRole.Qualifier, "manual:Alessandro");
        await _runRepository.AddAsync(otherRun);
        await _dbContext.SaveChangesAsync();

        await _repository.AppendAsync(BuildPending(_run.Id, 2));
        await _repository.AppendAsync(BuildPending(_run.Id, 1));
        await _repository.AppendAsync(BuildPending(otherRun.Id, 1));

        var result = await _repository.GetByRunAsync(_run.Id);

        Assert.Equal(2, result.Count);
        Assert.Equal(1, result[0].SequenceNumber);
        Assert.Equal(2, result[1].SequenceNumber);
    }

    [Fact]
    public async Task GetDecisionChainForContactAsync_ReturnsDecisionLinkedViaActivity()
    {
        var contact = Contact.Create("Spedizioni Adriatiche", "Mario Rossi", "Operations", "decisori", ContactSource.LinkedIn);
        _dbContext.Contacts.Add(contact);
        await _dbContext.SaveChangesAsync();

        var decision = await _repository.AppendAsync(BuildPending(_run.Id, 1));

        contact.MarkEmailSent("ricerca-01", decisionId: decision.Id);
        await _dbContext.SaveChangesAsync();

        var chain = await _repository.GetDecisionChainForContactAsync(contact.Id);

        var found = Assert.Single(chain);
        Assert.Equal(decision.Id, found.Id);
    }

    [Fact]
    public async Task GetDecisionChainForContactAsync_ReturnsDecisionMatchingTargetEvenWithoutLinkedActivity()
    {
        var contactId = Guid.NewGuid();
        var pending = new PendingAgentDecision(_run.Id, 1, DecisionType.PickAngle, $"Contact:{contactId}", "carenza-personale", "Applied", "motivo", 0.6, "cqs@1");
        var decision = await _repository.AppendAsync(pending);

        var chain = await _repository.GetDecisionChainForContactAsync(contactId);

        var found = Assert.Single(chain);
        Assert.Equal(decision.Id, found.Id);
    }

    [Fact]
    public async Task GetDecisionChainForContactAsync_UnrelatedContact_ReturnsEmpty()
    {
        await _repository.AppendAsync(BuildPending(_run.Id, 1));

        var chain = await _repository.GetDecisionChainForContactAsync(Guid.NewGuid());

        Assert.Empty(chain);
    }

    [Fact]
    public async Task GetByTargetAsync_ReturnsMatchingDecisions()
    {
        const string target = "Azienda:22222222-2222-2222-2222-222222222222";
        var pending = new PendingAgentDecision(_run.Id, 1, DecisionType.ScoreCompany, target, "80", "Applied", "motivo", 0.7, "cqs@1");
        await _repository.AppendAsync(pending);
        await _repository.AppendAsync(BuildPending(_run.Id, 2));

        var result = await _repository.GetByTargetAsync(target);

        var found = Assert.Single(result);
        Assert.Equal(target, found.Target);
    }
}
