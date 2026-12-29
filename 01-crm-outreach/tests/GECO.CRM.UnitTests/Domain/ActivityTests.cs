using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class ActivityTests
{
    [Fact]
    public void Create_WithoutDecisionId_LeavesLinkFieldsNull()
    {
        var activity = Activity.Create(Guid.NewGuid(), ActivityType.Nota, ActivityChannel.Manuale, ActivityActor.Utente, "nota");

        Assert.Null(activity.DecisionId);
        Assert.Null(activity.PlaybookVersion);
        Assert.Null(activity.TemplateVersionId);
    }

    [Fact]
    public void Create_WithDecisionId_SetsOnlyDecisionId()
    {
        var decisionId = Guid.NewGuid();
        var activity = Activity.Create(Guid.NewGuid(), ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker, decisionId: decisionId);

        Assert.Equal(decisionId, activity.DecisionId);
        Assert.Null(activity.PlaybookVersion);
    }

    [Fact]
    public void LinkDecision_SetsAllThreeFields()
    {
        var activity = Activity.Create(Guid.NewGuid(), ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker);
        var decisionId = Guid.NewGuid();

        activity.LinkDecision(decisionId, "cqs@2", "template-version-1");

        Assert.Equal(decisionId, activity.DecisionId);
        Assert.Equal("cqs@2", activity.PlaybookVersion);
        Assert.Equal("template-version-1", activity.TemplateVersionId);
    }

    [Fact]
    public void LinkDecision_CalledTwice_Throws()
    {
        var activity = Activity.Create(Guid.NewGuid(), ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker);
        activity.LinkDecision(Guid.NewGuid(), "cqs@1");

        Assert.Throws<InvalidOperationException>(() => activity.LinkDecision(Guid.NewGuid(), "cqs@2"));
    }

    [Fact]
    public void LinkDecision_OnActivityCreatedWithDecisionId_Throws()
    {
        var activity = Activity.Create(Guid.NewGuid(), ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker, decisionId: Guid.NewGuid());

        Assert.Throws<InvalidOperationException>(() => activity.LinkDecision(Guid.NewGuid(), "cqs@1"));
    }

    [Fact]
    public void LinkDecision_EmptyPlaybookVersion_Throws()
    {
        var activity = Activity.Create(Guid.NewGuid(), ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker);

        Assert.Throws<ArgumentException>(() => activity.LinkDecision(Guid.NewGuid(), ""));
    }
}
