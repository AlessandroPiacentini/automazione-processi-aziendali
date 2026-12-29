using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class DossierTests
{
    private const string ValidSources = """[{"url":"https://example.com","titolo":"Sito"}]""";
    private const string ValidContentWithEmptyControprove = """{"controprove":[]}""";
    private const string ValidContentWithControprove = """{"controprove":["ha già un fornitore concorrente"]}""";

    [Fact]
    public void Create_ValidInput_StartsAtVersion1()
    {
        var dossier = Dossier.Create(Guid.NewGuid(), null, DossierDepth.Medio, ValidContentWithEmptyControprove, ValidSources, 0.7, false);

        Assert.Equal(1, dossier.Version);
        Assert.False(dossier.IsSuperseded);
        Assert.Null(dossier.PreviousVersionId);
        Assert.NotNull(dossier.ExpiresAt);
    }

    [Fact]
    public void Create_ExpiresAt180DaysByDefault()
    {
        var before = DateTime.UtcNow.AddDays(180);
        var dossier = Dossier.Create(Guid.NewGuid(), null, DossierDepth.Leggero, ValidContentWithEmptyControprove, ValidSources, 0.5, false);
        var after = DateTime.UtcNow.AddDays(180);

        Assert.InRange(dossier.ExpiresAt!.Value, before.AddSeconds(-5), after.AddSeconds(5));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData(null)]
    public void Create_EmptyOrMissingSources_Throws(string? sourcesJson)
    {
        Assert.Throws<ArgumentException>(
            () => Dossier.Create(Guid.NewGuid(), null, DossierDepth.Medio, ValidContentWithEmptyControprove, sourcesJson!, 0.5, false));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("")]
    [InlineData(null)]
    public void Create_ContentJsonWithoutControprove_Throws(string? contentJson)
    {
        Assert.Throws<ArgumentException>(
            () => Dossier.Create(Guid.NewGuid(), null, DossierDepth.Medio, contentJson!, ValidSources, 0.5, false));
    }

    [Fact]
    public void Create_ControproveAsNonEmptyList_IsValid()
    {
        var dossier = Dossier.Create(Guid.NewGuid(), null, DossierDepth.Medio, ValidContentWithControprove, ValidSources, 0.5, false);

        Assert.Equal(ValidContentWithControprove, dossier.ContentJson);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    public void Create_ConfidenceOutOfRange_Throws(double confidence)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => Dossier.Create(Guid.NewGuid(), null, DossierDepth.Medio, ValidContentWithEmptyControprove, ValidSources, confidence, false));
    }

    [Fact]
    public void CreateNextVersion_IncrementsVersion_SupersedesPrevious()
    {
        var v1 = Dossier.Create(Guid.NewGuid(), null, DossierDepth.Leggero, ValidContentWithEmptyControprove, ValidSources, 0.4, false);

        var v2 = v1.CreateNextVersion(DossierDepth.Medio, ValidContentWithControprove, ValidSources, 0.8, false);

        Assert.True(v1.IsSuperseded);
        Assert.Equal(2, v2.Version);
        Assert.Equal(v1.Id, v2.PreviousVersionId);
        Assert.False(v2.IsSuperseded);
    }

    [Fact]
    public void CreateNextVersion_OnAlreadySuperseded_Throws()
    {
        var v1 = Dossier.Create(Guid.NewGuid(), null, DossierDepth.Leggero, ValidContentWithEmptyControprove, ValidSources, 0.4, false);
        v1.CreateNextVersion(DossierDepth.Medio, ValidContentWithControprove, ValidSources, 0.8, false);

        Assert.Throws<InvalidOperationException>(
            () => v1.CreateNextVersion(DossierDepth.Completo, ValidContentWithControprove, ValidSources, 0.9, false));
    }

    [Fact]
    public void Create_ContactIdNull_MeansAziendaLevelDossier()
    {
        var dossier = Dossier.Create(Guid.NewGuid(), null, DossierDepth.Medio, ValidContentWithEmptyControprove, ValidSources, 0.5, false);

        Assert.Null(dossier.ContactId);
    }
}
