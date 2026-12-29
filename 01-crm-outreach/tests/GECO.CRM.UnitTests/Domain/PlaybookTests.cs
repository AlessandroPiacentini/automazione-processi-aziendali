using GECO.CRM.Domain.Entities;

namespace GECO.CRM.UnitTests.Domain;

public class PlaybookTests
{
    [Fact]
    public void Create_StartsAtVersion1_NotSuperseded_NoPreviousVersion()
    {
        var verticalId = Guid.NewGuid();

        var playbook = Playbook.Create(verticalId, "{}", "prima versione", "Alessandro");

        Assert.Equal(verticalId, playbook.VerticalId);
        Assert.Equal(1, playbook.Version);
        Assert.False(playbook.IsSuperseded);
        Assert.Null(playbook.PreviousVersionId);
    }

    [Theory]
    [InlineData("", "motivo", "Alessandro")]
    [InlineData("{}", "", "Alessandro")]
    [InlineData("{}", "motivo", "")]
    public void Create_MissingRequiredField_Throws(string contentJson, string changeReason, string createdBy)
    {
        Assert.Throws<ArgumentException>(() => Playbook.Create(Guid.NewGuid(), contentJson, changeReason, createdBy));
    }

    [Fact]
    public void CreateNextVersion_IncrementsVersionAndLinksToPrevious()
    {
        var v1 = Playbook.Create(Guid.NewGuid(), "{\"v\":1}", "prima versione", "Alessandro");

        var v2 = v1.CreateNextVersion("{\"v\":2}", "corretto angolo X", "Analyst");

        Assert.Equal(2, v2.Version);
        Assert.Equal(v1.Id, v2.PreviousVersionId);
        Assert.Equal(v1.VerticalId, v2.VerticalId);
        Assert.False(v2.IsSuperseded);
    }

    [Fact]
    public void CreateNextVersion_MarksPreviousVersionAsSuperseded()
    {
        var v1 = Playbook.Create(Guid.NewGuid(), "{\"v\":1}", "prima versione", "Alessandro");

        v1.CreateNextVersion("{\"v\":2}", "corretto angolo X", "Analyst");

        Assert.True(v1.IsSuperseded);
    }

    [Fact]
    public void CreateNextVersion_EmptyChangeReason_Throws()
    {
        var v1 = Playbook.Create(Guid.NewGuid(), "{\"v\":1}", "prima versione", "Alessandro");

        Assert.Throws<ArgumentException>(() => v1.CreateNextVersion("{\"v\":2}", "", "Analyst"));
    }

    [Fact]
    public void CreateNextVersion_OnAlreadySupersededVersion_Throws()
    {
        var v1 = Playbook.Create(Guid.NewGuid(), "{\"v\":1}", "prima versione", "Alessandro");
        v1.CreateNextVersion("{\"v\":2}", "corretto angolo X", "Analyst");

        Assert.Throws<InvalidOperationException>(() => v1.CreateNextVersion("{\"v\":3}", "altra modifica", "Analyst"));
    }

    [Fact]
    public void Create_VersionLabelOptional_DefaultsToNull()
    {
        var playbook = Playbook.Create(Guid.NewGuid(), "{}", "prima versione", "Alessandro");

        Assert.Null(playbook.VersionLabel);
    }

    [Fact]
    public void CreateNextVersion_PropagatesVersionLabel()
    {
        var v1 = Playbook.Create(Guid.NewGuid(), "{\"v\":1}", "prima versione", "Alessandro", versionLabel: "v1");

        var v2 = v1.CreateNextVersion("{\"v\":2}", "corretto angolo X", "Analyst", versionLabel: "v2-angoli-rivisti");

        Assert.Equal("v1", v1.VersionLabel);
        Assert.Equal("v2-angoli-rivisti", v2.VersionLabel);
    }
}
