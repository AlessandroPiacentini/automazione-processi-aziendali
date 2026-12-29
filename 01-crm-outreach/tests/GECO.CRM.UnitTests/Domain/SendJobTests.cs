using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class SendJobTests
{
    [Fact]
    public void Create_StartsInCoda()
    {
        var job = SendJob.Create(Guid.NewGuid(), "ricerca-01");

        Assert.Equal(SendStatus.InCoda, job.Status);
        Assert.Null(job.SentAt);
    }

    [Fact]
    public void MarkSent_SetsStatusAndSentAt()
    {
        var job = SendJob.Create(Guid.NewGuid(), "ricerca-01");

        job.MarkSent();

        Assert.Equal(SendStatus.Inviata, job.Status);
        Assert.NotNull(job.SentAt);
    }

    [Fact]
    public void MarkFailed_SetsStatusAndError()
    {
        var job = SendJob.Create(Guid.NewGuid(), "ricerca-01");

        job.MarkFailed("SMTP session limit exceeded");

        Assert.Equal(SendStatus.Fallita, job.Status);
        Assert.Equal("SMTP session limit exceeded", job.Error);
    }

    [Fact]
    public void Create_WithDecisionId_SetsIt()
    {
        var decisionId = Guid.NewGuid();

        var job = SendJob.Create(Guid.NewGuid(), "ricerca-01", decisionId: decisionId);

        Assert.Equal(decisionId, job.DecisionId);
    }

    [Fact]
    public void Create_WithoutDecisionId_IsNull()
    {
        var job = SendJob.Create(Guid.NewGuid(), "ricerca-01");

        Assert.Null(job.DecisionId);
    }
}
