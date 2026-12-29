using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class VerticalTests
{
    private const string ValidPlaybookContent = """
        {
          "fonti": [{"nome": "a"}, {"nome": "b"}],
          "angoli": [{"id": "1", "prova": "prova uno"}, {"id": "2", "prova": "prova due"}],
          "soglie": {"cap_giornaliero": 25},
          "vincoli_normativi": []
        }
        """;

    [Fact]
    public void Create_StartsInBozza_NormalizesKeyToLowercase()
    {
        var vertical = Vertical.Create("  DOGANE  ", "Dogane");

        Assert.Equal("dogane", vertical.Key);
        Assert.Equal(VerticalStatus.Bozza, vertical.Status);
        Assert.Null(vertical.ActivatedAt);
        Assert.Equal(vertical.CreatedAt, vertical.UpdatedAt);
    }

    [Fact]
    public void Rename_UpdatesUpdatedAt()
    {
        var vertical = Vertical.Create("dogane", "Dogane");
        var createdUpdatedAt = vertical.UpdatedAt;

        vertical.Rename("Dogane e Trasporti");

        Assert.True(vertical.UpdatedAt >= createdUpdatedAt);
    }

    [Theory]
    [InlineData("", "Dogane")]
    [InlineData("dogane", "")]
    public void Create_MissingRequiredField_Throws(string key, string name)
    {
        Assert.Throws<ArgumentException>(() => Vertical.Create(key, name));
    }

    [Fact]
    public void Activate_WithReadyPlaybook_SetsAttivoAndActivatedAt()
    {
        var vertical = Vertical.Create("dogane", "Dogane");
        var playbook = Playbook.Create(vertical.Id, ValidPlaybookContent, "bozza iniziale", "Alessandro");

        vertical.Activate(playbook);

        Assert.Equal(VerticalStatus.Attivo, vertical.Status);
        Assert.NotNull(vertical.ActivatedAt);
    }

    [Fact]
    public void Activate_PlaybookMissingSources_ThrowsListingWhatIsMissing()
    {
        var vertical = Vertical.Create("dogane", "Dogane");
        const string incompleteContent = """
            {
              "fonti": [],
              "angoli": [{"id": "1", "prova": "x"}, {"id": "2", "prova": "y"}],
              "soglie": {"cap_giornaliero": 25},
              "vincoli_normativi": []
            }
            """;
        var playbook = Playbook.Create(vertical.Id, incompleteContent, "bozza iniziale", "Alessandro");

        var ex = Assert.Throws<InvalidOperationException>(() => vertical.Activate(playbook));

        Assert.Contains("fonti", ex.Message);
    }

    [Fact]
    public void Activate_PlaybookFromAnotherVertical_Throws()
    {
        var vertical = Vertical.Create("dogane", "Dogane");
        var otherVertical = Vertical.Create("cad", "CAD");
        var playbook = Playbook.Create(otherVertical.Id, ValidPlaybookContent, "bozza iniziale", "Alessandro");

        Assert.Throws<ArgumentException>(() => vertical.Activate(playbook));
    }

    [Fact]
    public void Activate_SupersededPlaybook_Throws()
    {
        var vertical = Vertical.Create("dogane", "Dogane");
        var v1 = Playbook.Create(vertical.Id, ValidPlaybookContent, "bozza iniziale", "Alessandro");
        v1.CreateNextVersion(ValidPlaybookContent, "aggiornamento", "Analyst");

        Assert.Throws<ArgumentException>(() => vertical.Activate(v1));
    }

    [Fact]
    public void Pause_EmptyReason_Throws()
    {
        var vertical = Vertical.Create("dogane", "Dogane");

        Assert.Throws<ArgumentException>(() => vertical.Pause(""));
    }

    [Fact]
    public void Pause_SetsStatusAndReason()
    {
        var vertical = Vertical.Create("dogane", "Dogane");

        vertical.Pause("150 contatti, zero interesse");

        Assert.Equal(VerticalStatus.InPausa, vertical.Status);
        Assert.Equal("150 contatti, zero interesse", vertical.PauseReason);
    }

    [Fact]
    public void Archive_EmptyReason_Throws()
    {
        var vertical = Vertical.Create("dogane", "Dogane");

        Assert.Throws<ArgumentException>(() => vertical.Archive(""));
    }

    [Fact]
    public void Rename_UpdatesName_KeyUnchanged()
    {
        var vertical = Vertical.Create("dogane", "Dogane");

        vertical.Rename("Dogane e Trasporti");

        Assert.Equal("Dogane e Trasporti", vertical.Name);
        Assert.Equal("dogane", vertical.Key);
    }

    [Fact]
    public void Rename_EmptyName_Throws()
    {
        var vertical = Vertical.Create("dogane", "Dogane");

        Assert.Throws<ArgumentException>(() => vertical.Rename(""));
    }
}
