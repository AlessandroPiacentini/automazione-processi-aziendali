using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class MessageTemplateVersionTests
{
    private static MessageTemplateVersion CreateChampion() =>
        MessageTemplateVersion.Create(null, "ricerca-01", 1, "champion", "Oggetto", "<p>Corpo</p>", null, "Versione iniziale");

    [Fact]
    public void Create_ValidInput_StartsAttivoWithZeroCounters()
    {
        var version = CreateChampion();

        Assert.Equal(TemplateArmStatus.Attivo, version.Status);
        Assert.Equal(0, version.SendsCount);
        Assert.Equal(0, version.RepliesCount);
        Assert.Equal(0, version.PositiveRepliesCount);
        Assert.Null(version.PromotedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EmptyChangeReason_Throws(string reason)
    {
        Assert.Throws<ArgumentException>(() => MessageTemplateVersion.Create(null, "ricerca-01", 1, "champion", "Oggetto", "<p>Corpo</p>", null, reason));
    }

    [Fact]
    public void Create_VersionBelowOne_Throws()
    {
        Assert.Throws<ArgumentException>(() => MessageTemplateVersion.Create(null, "ricerca-01", 0, "champion", "Oggetto", "<p>Corpo</p>", null, "x"));
    }

    [Fact]
    public void IncrementSends_IncreasesCounter()
    {
        var version = CreateChampion();

        version.IncrementSends();
        version.IncrementSends();

        Assert.Equal(2, version.SendsCount);
    }

    [Fact]
    public void RecordReply_Positive_IncrementsBothCounters()
    {
        var version = CreateChampion();

        version.RecordReply(positive: true);

        Assert.Equal(1, version.RepliesCount);
        Assert.Equal(1, version.PositiveRepliesCount);
    }

    [Fact]
    public void RecordReply_NotPositive_IncrementsOnlyReplies()
    {
        var version = CreateChampion();

        version.RecordReply(positive: false);

        Assert.Equal(1, version.RepliesCount);
        Assert.Equal(0, version.PositiveRepliesCount);
    }

    [Fact]
    public void Promote_FromAttivo_SetsVincitoreAndPromotedAt()
    {
        var version = CreateChampion();

        version.Promote();

        Assert.Equal(TemplateArmStatus.Vincitore, version.Status);
        Assert.NotNull(version.PromotedAt);
    }

    [Fact]
    public void Promote_AlreadyPromoted_Throws()
    {
        var version = CreateChampion();
        version.Promote();

        Assert.Throws<InvalidOperationException>(() => version.Promote());
    }

    [Fact]
    public void MarkLosing_FromAttivo_SetsPerdente()
    {
        var version = CreateChampion();

        version.MarkLosing();

        Assert.Equal(TemplateArmStatus.Perdente, version.Status);
    }

    [Fact]
    public void MarkLosing_OnVincitore_Throws()
    {
        var version = CreateChampion();
        version.Promote();

        Assert.Throws<InvalidOperationException>(() => version.MarkLosing());
    }

    [Fact]
    public void Retire_FromAttivo_SetsRitirato()
    {
        var version = CreateChampion();

        version.Retire();

        Assert.Equal(TemplateArmStatus.Ritirato, version.Status);
    }

    [Fact]
    public void Retire_OnVincitore_Throws()
    {
        var version = CreateChampion();
        version.Promote();

        Assert.Throws<InvalidOperationException>(() => version.Retire());
    }
}
