using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class AgentRunTests
{
    [Fact]
    public void Create_StartsInCorso()
    {
        var run = AgentRun.Create("Sourcing", AgentRole.Sourcer, "schedule:daily-0900");

        Assert.Equal(RunStatus.InCorso, run.Status);
        Assert.Null(run.CompletedAt);
        Assert.Equal(0, run.DecisionsCount);
    }

    [Theory]
    [InlineData("", "manual:Alessandro")]
    [InlineData("Sourcing", "")]
    public void Create_MissingRequiredField_Throws(string runType, string triggeredBy)
    {
        Assert.Throws<ArgumentException>(() => AgentRun.Create(runType, AgentRole.Sourcer, triggeredBy));
    }

    [Fact]
    public void Complete_SetsStatusAndSummary()
    {
        var run = AgentRun.Create("Sourcing", AgentRole.Sourcer, "manual:Alessandro");

        run.Complete("12 candidati trovati", additionalCostUnits: 5.5);

        Assert.Equal(RunStatus.Completato, run.Status);
        Assert.NotNull(run.CompletedAt);
        Assert.Equal("12 candidati trovati", run.SummaryText);
        Assert.Equal(5.5, run.EstimatedCostUnits);
    }

    [Fact]
    public void Complete_AlreadyCompleted_Throws()
    {
        var run = AgentRun.Create("Sourcing", AgentRole.Sourcer, "manual:Alessandro");
        run.Complete("fatto");

        Assert.Throws<InvalidOperationException>(() => run.Complete("di nuovo"));
    }

    [Fact]
    public void Fail_SetsStatusAndError()
    {
        var run = AgentRun.Create("Sourcing", AgentRole.Sourcer, "manual:Alessandro");

        run.Fail("timeout verso la fonte esterna");

        Assert.Equal(RunStatus.Fallito, run.Status);
        Assert.Equal("timeout verso la fonte esterna", run.Error);
    }

    [Fact]
    public void MarkInterrupted_FromInCorso_SetsStatus()
    {
        var run = AgentRun.Create("Sourcing", AgentRole.Sourcer, "manual:Alessandro");

        run.MarkInterrupted();

        Assert.Equal(RunStatus.Interrotto, run.Status);
        Assert.NotNull(run.CompletedAt);
    }

    [Fact]
    public void MarkInterrupted_OnAlreadyCompletedRun_IsNoOp()
    {
        var run = AgentRun.Create("Sourcing", AgentRole.Sourcer, "manual:Alessandro");
        run.Complete("fatto");
        var completedAt = run.CompletedAt;

        run.MarkInterrupted();

        Assert.Equal(RunStatus.Completato, run.Status);
        Assert.Equal(completedAt, run.CompletedAt);
    }

    [Fact]
    public void IncrementCounters_AccumulateCorrectly()
    {
        var run = AgentRun.Create("Sourcing", AgentRole.Sourcer, "manual:Alessandro");

        run.IncrementDecisionsCount();
        run.IncrementDecisionsCount();
        run.IncrementEscalationsCount();
        run.IncrementItemsProcessed(5);

        Assert.Equal(2, run.DecisionsCount);
        Assert.Equal(1, run.EscalationsCount);
        Assert.Equal(5, run.ItemsProcessed);
    }
}
