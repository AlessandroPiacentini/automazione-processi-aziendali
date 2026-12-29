using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Experiments;

namespace GECO.CRM.UnitTests.Domain;

public class MessageTemplateVersionCountersTests
{
    [Fact]
    public void Recalculate_NoActivities_ReturnsZeroes()
    {
        var (sends, replies, positive) = MessageTemplateVersionCounters.Recalculate(Guid.NewGuid(), []);

        Assert.Equal(0, sends);
        Assert.Equal(0, replies);
        Assert.Equal(0, positive);
    }

    [Fact]
    public void Recalculate_SendsWithoutReplies_CountsOnlySends()
    {
        var versionId = Guid.NewGuid();
        var contactA = Guid.NewGuid();
        var contactB = Guid.NewGuid();
        var now = DateTime.UtcNow;

        List<Activity> activities =
        [
            Activity.Create(contactA, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker, null, now, templateKey: "x", messageTemplateVersionId: versionId),
            Activity.Create(contactB, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker, null, now, templateKey: "x", messageTemplateVersionId: versionId),
        ];

        var (sends, replies, positive) = MessageTemplateVersionCounters.Recalculate(versionId, activities);

        Assert.Equal(2, sends);
        Assert.Equal(0, replies);
        Assert.Equal(0, positive);
    }

    [Fact]
    public void Recalculate_ReplyAfterSend_CountsAsReply()
    {
        var versionId = Guid.NewGuid();
        var contact = Guid.NewGuid();
        var sentAt = DateTime.UtcNow;

        List<Activity> activities =
        [
            Activity.Create(contact, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker, null, sentAt, templateKey: "x", messageTemplateVersionId: versionId),
            Activity.Create(contact, ActivityType.EmailRisposta, ActivityChannel.Email, ActivityActor.Worker, null, sentAt.AddHours(1), outcome: ActivityOutcome.Neutra),
        ];

        var (sends, replies, positive) = MessageTemplateVersionCounters.Recalculate(versionId, activities);

        Assert.Equal(1, sends);
        Assert.Equal(1, replies);
        Assert.Equal(0, positive);
    }

    [Fact]
    public void Recalculate_PositiveReplyAfterSend_CountsAsPositive()
    {
        var versionId = Guid.NewGuid();
        var contact = Guid.NewGuid();
        var sentAt = DateTime.UtcNow;

        List<Activity> activities =
        [
            Activity.Create(contact, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker, null, sentAt, templateKey: "x", messageTemplateVersionId: versionId),
            Activity.Create(contact, ActivityType.EmailRisposta, ActivityChannel.Email, ActivityActor.Worker, null, sentAt.AddHours(1), outcome: ActivityOutcome.Positiva),
        ];

        var (sends, replies, positive) = MessageTemplateVersionCounters.Recalculate(versionId, activities);

        Assert.Equal(1, replies);
        Assert.Equal(1, positive);
    }

    [Fact]
    public void Recalculate_ReplyBeforeSend_NotAttributed()
    {
        // Una risposta precedente al primo invio di questo braccio non può essergli attribuita
        // (es. un contatto storico che aveva già risposto a un touch precedente non tracciato).
        var versionId = Guid.NewGuid();
        var contact = Guid.NewGuid();
        var sentAt = DateTime.UtcNow;

        List<Activity> activities =
        [
            Activity.Create(contact, ActivityType.EmailRisposta, ActivityChannel.Email, ActivityActor.Worker, null, sentAt.AddHours(-1), outcome: ActivityOutcome.Positiva),
            Activity.Create(contact, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker, null, sentAt, templateKey: "x", messageTemplateVersionId: versionId),
        ];

        var (sends, replies, positive) = MessageTemplateVersionCounters.Recalculate(versionId, activities);

        Assert.Equal(1, sends);
        Assert.Equal(0, replies);
        Assert.Equal(0, positive);
    }

    [Fact]
    public void Recalculate_ActivityForDifferentVersion_Ignored()
    {
        var versionId = Guid.NewGuid();
        var otherVersionId = Guid.NewGuid();
        var contact = Guid.NewGuid();
        var now = DateTime.UtcNow;

        List<Activity> activities =
        [
            Activity.Create(contact, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker, null, now, templateKey: "x", messageTemplateVersionId: otherVersionId),
        ];

        var (sends, replies, positive) = MessageTemplateVersionCounters.Recalculate(versionId, activities);

        Assert.Equal(0, sends);
    }
}
