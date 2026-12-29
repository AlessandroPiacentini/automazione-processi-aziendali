using GECO.CRM.Domain.Entities;

namespace GECO.CRM.UnitTests.Domain;

public class ForbiddenPhraseTests
{
    [Fact]
    public void Create_StartsActive()
    {
        var phrase = ForbiddenPhrase.Create("frase di prova", "motivo", "Alessandro");

        Assert.True(phrase.IsActive);
        Assert.Null(phrase.DeactivatedBy);
        Assert.Null(phrase.DeactivatedAt);
    }

    [Fact]
    public void Create_GlobalByDefault()
    {
        var phrase = ForbiddenPhrase.Create("frase", "motivo", "Alessandro");

        Assert.Null(phrase.VerticalId);
    }

    [Theory]
    [InlineData("", "motivo", "Alessandro")]
    [InlineData("frase", "", "Alessandro")]
    [InlineData("frase", "motivo", "")]
    public void Create_MissingRequiredField_Throws(string phrase, string reason, string addedBy)
    {
        Assert.Throws<ArgumentException>(() => ForbiddenPhrase.Create(phrase, reason, addedBy));
    }

    [Fact]
    public void Deactivate_SetsFieldsFromDeactivator_NotFromAddedBy()
    {
        var phrase = ForbiddenPhrase.Create("frase", "motivo aggiunta", "Agent:MCP");

        phrase.Deactivate("Alessandro", "non più pertinente");

        Assert.False(phrase.IsActive);
        Assert.Equal("Alessandro", phrase.DeactivatedBy);
        Assert.Equal("non più pertinente", phrase.DeactivationReason);
        Assert.NotNull(phrase.DeactivatedAt);
        Assert.Equal("Agent:MCP", phrase.AddedBy); // invariato: chi ha aggiunto resta chi ha aggiunto
    }

    [Fact]
    public void Deactivate_CalledTwice_Throws()
    {
        var phrase = ForbiddenPhrase.Create("frase", "motivo", "Alessandro");
        phrase.Deactivate("Alessandro", "prima disattivazione");

        Assert.Throws<InvalidOperationException>(() => phrase.Deactivate("Alessandro", "seconda"));
    }

    [Theory]
    [InlineData("", "motivo")]
    [InlineData("Alessandro", "")]
    public void Deactivate_MissingRequiredField_Throws(string deactivatedBy, string reason)
    {
        var phrase = ForbiddenPhrase.Create("frase", "motivo", "Alessandro");

        Assert.Throws<ArgumentException>(() => phrase.Deactivate(deactivatedBy, reason));
    }
}
