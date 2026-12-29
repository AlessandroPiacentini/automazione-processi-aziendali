using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Predictions;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace GECO.CRM.IntegrationTests.Predictions;

public class PredictionResolverServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private PredictionResolverService _resolver = null!;
    private AgentDecisionRepository _decisionRepository = null!;
    private AgentRunRepository _runRepository = null!;
    private Contact _contact = null!;
    private AgentRun _run = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _resolver = new PredictionResolverService(_dbContext, NullLogger<PredictionResolverService>.Instance);
        _decisionRepository = new AgentDecisionRepository(_dbContext);
        _runRepository = new AgentRunRepository(_dbContext);

        _contact = Contact.Create("Spedizioni Adriatiche", "Mario Rossi", "Operations", "decisori", ContactSource.LinkedIn);
        _dbContext.Contacts.Add(_contact);

        _run = AgentRun.Create("Outreach", AgentRole.Writer, "manual:Alessandro");
        await _runRepository.AddAsync(_run);
        await _dbContext.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task<AgentDecision> AppendDecisionForContactAsync() =>
        await _decisionRepository.AppendAsync(new PendingAgentDecision(
            _run.Id, 1, DecisionType.WriteMessage, $"Contact:{_contact.Id}", "angolo-carenza-personale", "Applied",
            "annunci aperti da 4 mesi", 0.6, "cqs@1"));

    /// <summary>
    /// Registra un'activity con timestamp esplicito, garantito dentro [decision.Timestamp, horizonAt]
    /// (mai dopo horizonAt, come richiederebbe un vero invio→risposta entro l'orizzonte): il test non
    /// può affidarsi all'orologio reale per "prima/dopo", perché AgentDecision.Create timbra sempre
    /// col now reale e qui serve un orizzonte già scaduto (per essere "dovuto" al resolver) che
    /// contenga comunque l'evento — le due esigenze sono in conflitto se si usa solo DateTime.UtcNow.
    /// </summary>
    private async Task AddActivityWithinWindowAsync(ActivityType type, DateTime withinWindowAt, ActivityOutcome? outcome = null)
    {
        var activity = Activity.Create(_contact.Id, type, ActivityChannel.Email, ActivityActor.Worker, "testo", withinWindowAt, outcome: outcome);
        await _dbContext.Activities.AddAsync(activity);
        await _dbContext.SaveChangesAsync();
    }

    [Fact]
    public async Task RunAsync_ExpiredHorizonWithReplyRecorded_ResolvesAsTrue()
    {
        var decision = await AppendDecisionForContactAsync();
        var horizonAt = DateTime.UtcNow; // >= decision.Timestamp per costruzione, e già "dovuto" quando il resolver gira poco dopo
        var prediction = Prediction.Create(decision.Id, PredictionType.ReplyProbability, 0.4, horizonAt);
        _dbContext.Predictions.Add(prediction);
        await AddActivityWithinWindowAsync(ActivityType.EmailRisposta, decision.Timestamp);

        var result = await _resolver.RunAsync();

        Assert.Equal(1, result.Resolved);
        var reloaded = await _dbContext.Predictions.AsNoTracking().SingleAsync(p => p.Id == prediction.Id);
        Assert.True(reloaded.ActualOutcome);
        Assert.NotNull(reloaded.BrierScore);
    }

    [Fact]
    public async Task RunAsync_ExpiredHorizonWithoutReply_ResolvesAsFalse()
    {
        var decision = await AppendDecisionForContactAsync();
        var prediction = Prediction.Create(decision.Id, PredictionType.ReplyProbability, 0.4, DateTime.UtcNow);
        _dbContext.Predictions.Add(prediction);
        await _dbContext.SaveChangesAsync();

        var result = await _resolver.RunAsync();

        Assert.Equal(1, result.Resolved);
        var reloaded = await _dbContext.Predictions.AsNoTracking().SingleAsync(p => p.Id == prediction.Id);
        Assert.False(reloaded.ActualOutcome);
    }

    [Fact]
    public async Task RunAsync_RunTwice_DoesNotReTouchAlreadyResolvedPrediction()
    {
        var decision = await AppendDecisionForContactAsync();
        var horizonAt = DateTime.UtcNow;
        var prediction = Prediction.Create(decision.Id, PredictionType.ReplyProbability, 0.4, horizonAt);
        _dbContext.Predictions.Add(prediction);
        await AddActivityWithinWindowAsync(ActivityType.EmailRisposta, decision.Timestamp);

        var first = await _resolver.RunAsync();
        var firstResolvedAt = (await _dbContext.Predictions.AsNoTracking().SingleAsync(p => p.Id == prediction.Id)).ResolvedAt;

        var second = await _resolver.RunAsync();
        var secondResolvedAt = (await _dbContext.Predictions.AsNoTracking().SingleAsync(p => p.Id == prediction.Id)).ResolvedAt;

        Assert.Equal(1, first.Resolved);
        Assert.Equal(0, second.Resolved);
        Assert.Equal(firstResolvedAt, secondResolvedAt);
    }

    [Fact]
    public async Task RunAsync_HorizonNotYetDue_LeavesUnresolved()
    {
        var decision = await AppendDecisionForContactAsync();
        var prediction = Prediction.Create(decision.Id, PredictionType.ReplyProbability, 0.4, DateTime.UtcNow.AddDays(7));
        _dbContext.Predictions.Add(prediction);
        await _dbContext.SaveChangesAsync();

        var result = await _resolver.RunAsync();

        Assert.Equal(0, result.Resolved);
        var reloaded = await _dbContext.Predictions.AsNoTracking().SingleAsync(p => p.Id == prediction.Id);
        Assert.Null(reloaded.ActualOutcome);
    }

    [Fact]
    public async Task RunAsync_PositiveReplyProbability_NegativeReply_ResolvesFalse()
    {
        var decision = await AppendDecisionForContactAsync();
        var horizonAt = DateTime.UtcNow;
        var prediction = Prediction.Create(decision.Id, PredictionType.PositiveReplyProbability, 0.4, horizonAt);
        _dbContext.Predictions.Add(prediction);
        await AddActivityWithinWindowAsync(ActivityType.EmailRisposta, decision.Timestamp, ActivityOutcome.Negativa);

        await _resolver.RunAsync();

        var reloaded = await _dbContext.Predictions.AsNoTracking().SingleAsync(p => p.Id == prediction.Id);
        Assert.False(reloaded.ActualOutcome);
    }

    [Fact]
    public async Task RunAsync_PositiveReplyProbability_PositiveReply_ResolvesTrue()
    {
        var decision = await AppendDecisionForContactAsync();
        var horizonAt = DateTime.UtcNow;
        var prediction = Prediction.Create(decision.Id, PredictionType.PositiveReplyProbability, 0.4, horizonAt);
        _dbContext.Predictions.Add(prediction);
        await AddActivityWithinWindowAsync(ActivityType.EmailRisposta, decision.Timestamp, ActivityOutcome.Positiva);

        await _resolver.RunAsync();

        var reloaded = await _dbContext.Predictions.AsNoTracking().SingleAsync(p => p.Id == prediction.Id);
        Assert.True(reloaded.ActualOutcome);
    }

    [Fact]
    public async Task RunAsync_BounceRisk_ResolvesTrueWhenBounced()
    {
        var decision = await AppendDecisionForContactAsync();
        var horizonAt = DateTime.UtcNow;
        var prediction = Prediction.Create(decision.Id, PredictionType.BounceRisk, 0.2, horizonAt);
        _dbContext.Predictions.Add(prediction);
        await AddActivityWithinWindowAsync(ActivityType.EmailBounce, decision.Timestamp);

        await _resolver.RunAsync();

        var reloaded = await _dbContext.Predictions.AsNoTracking().SingleAsync(p => p.Id == prediction.Id);
        Assert.True(reloaded.ActualOutcome);
    }

    [Fact]
    public async Task RunAsync_BounceRisk_ResolvesFalseWhenNoBounce()
    {
        var decision = await AppendDecisionForContactAsync();
        var prediction = Prediction.Create(decision.Id, PredictionType.BounceRisk, 0.2, DateTime.UtcNow);
        _dbContext.Predictions.Add(prediction);
        await _dbContext.SaveChangesAsync();

        await _resolver.RunAsync();

        var reloaded = await _dbContext.Predictions.AsNoTracking().SingleAsync(p => p.Id == prediction.Id);
        Assert.False(reloaded.ActualOutcome);
    }

    [Fact]
    public async Task RunAsync_FitAccuracyPrediction_IsSkippedNotResolved()
    {
        var decision = await AppendDecisionForContactAsync();
        var prediction = Prediction.Create(decision.Id, PredictionType.FitAccuracy, 0.7, DateTime.UtcNow);
        _dbContext.Predictions.Add(prediction);
        await _dbContext.SaveChangesAsync();

        var result = await _resolver.RunAsync();

        Assert.Equal(0, result.Resolved);
        Assert.Equal(1, result.Skipped);
    }
}
