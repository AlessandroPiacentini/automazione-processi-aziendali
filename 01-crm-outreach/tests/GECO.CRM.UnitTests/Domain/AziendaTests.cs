using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class AziendaTests
{
    [Fact]
    public void Create_ComputesNormalizedName_StartsInCandidata()
    {
        var azienda = Azienda.Create(Guid.NewGuid(), "Spedizioni Adriatiche S.r.l.", "LinkedIn");

        Assert.Equal("spedizioni adriatiche", azienda.NameNormalized);
        Assert.Equal(AziendaStatus.Candidata, azienda.Status);
        Assert.Equal(0, azienda.FitScore);
    }

    [Theory]
    [InlineData("", "LinkedIn")]
    [InlineData("Spedizioni Adriatiche", "")]
    public void Create_MissingRequiredField_Throws(string name, string sourceName)
    {
        Assert.Throws<ArgumentException>(() => Azienda.Create(Guid.NewGuid(), name, sourceName));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(150)]
    public void Qualify_ScoreOutOfRange_Throws(int score)
    {
        var azienda = Azienda.Create(Guid.NewGuid(), "Spedizioni Adriatiche", "LinkedIn");

        Assert.Throws<ArgumentOutOfRangeException>(() => azienda.Qualify(score, "buon fit"));
    }

    [Fact]
    public void Qualify_EmptyReason_Throws()
    {
        var azienda = Azienda.Create(Guid.NewGuid(), "Spedizioni Adriatiche", "LinkedIn");

        Assert.Throws<ArgumentException>(() => azienda.Qualify(80, ""));
    }

    [Fact]
    public void Qualify_ValidScore_SetsStatusAndScore()
    {
        var azienda = Azienda.Create(Guid.NewGuid(), "Spedizioni Adriatiche", "LinkedIn");

        azienda.Qualify(80, "annunci aperti per operations da 4 mesi");

        Assert.Equal(80, azienda.FitScore);
        Assert.Equal(AziendaStatus.Qualificata, azienda.Status);
        Assert.Equal("annunci aperti per operations da 4 mesi", azienda.FitReason);
    }

    [Fact]
    public void Discard_EmptyReason_Throws()
    {
        var azienda = Azienda.Create(Guid.NewGuid(), "Spedizioni Adriatiche", "LinkedIn");

        Assert.Throws<ArgumentException>(() => azienda.Discard(""));
    }

    [Fact]
    public void Discard_SetsStatusAndReason()
    {
        var azienda = Azienda.Create(Guid.NewGuid(), "Spedizioni Adriatiche", "LinkedIn");

        azienda.Discard("già cliente di un concorrente");

        Assert.Equal(AziendaStatus.Scartata, azienda.Status);
        Assert.Equal("già cliente di un concorrente", azienda.DiscardReason);
    }

    [Fact]
    public void MarkAsClient_SetsStatusAndClearsDiscardReason()
    {
        var azienda = Azienda.Create(Guid.NewGuid(), "Spedizioni Adriatiche", "LinkedIn");
        azienda.Discard("non risponde più");

        azienda.MarkAsClient();

        Assert.Equal(AziendaStatus.Cliente, azienda.Status);
        Assert.Null(azienda.DiscardReason);
    }

    [Fact]
    public void SetEmailDomain_SetsField()
    {
        var azienda = Azienda.Create(Guid.NewGuid(), "Spedizioni Adriatiche", "LinkedIn");

        azienda.SetEmailDomain("spedizioniadriatiche.example");

        Assert.Equal("spedizioniadriatiche.example", azienda.EmailDomain);
    }

    [Fact]
    public void Rename_UpdatesNameAndNormalizedName()
    {
        var azienda = Azienda.Create(Guid.NewGuid(), "Spedizioni Adriatiche", "LinkedIn");

        azienda.Rename("Spedizioni Adriatiche S.r.l.");

        Assert.Equal("Spedizioni Adriatiche S.r.l.", azienda.Name);
        Assert.Equal("spedizioni adriatiche", azienda.NameNormalized);
    }

    [Fact]
    public void Rename_EmptyName_Throws()
    {
        var azienda = Azienda.Create(Guid.NewGuid(), "Spedizioni Adriatiche", "LinkedIn");

        Assert.Throws<ArgumentException>(() => azienda.Rename(""));
    }

    [Fact]
    public void UpdateDetails_OnlyAppliesProvidedFields()
    {
        var azienda = Azienda.Create(Guid.NewGuid(), "Spedizioni Adriatiche", "LinkedIn", city: "Roma");

        azienda.UpdateDetails(city: "Ancona", employees: 40);

        Assert.Equal("Ancona", azienda.City);
        Assert.Equal(40, azienda.Employees);
        Assert.Null(azienda.Province);
    }
}
