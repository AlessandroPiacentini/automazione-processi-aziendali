using GECO.CRM.Domain.Validation;

namespace GECO.CRM.UnitTests.Domain;

public class PhraseCheckerTests
{
    private const string KnownPhrase = "è ancora manuale o l'avete già automatizzata?";

    [Theory]
    [InlineData("E' ancora manuale o l'avete gia automatizzata ?")]
    [InlineData("è ancora manuale o l'avete già automatizzata?")]
    [InlineData("È ANCORA MANUALE O L'AVETE GIÀ AUTOMATIZZATA?")]
    [InlineData("  è   ancora  manuale o l'avete già automatizzata?  ")]
    public void FindMatch_DifferentAccentsApostrophesAndSpacing_StillMatches(string variant)
    {
        var text = $"Buongiorno, {variant} Fatemi sapere.";

        var match = PhraseChecker.FindMatch(text, [KnownPhrase]);

        Assert.Equal(KnownPhrase, match);
    }

    [Fact]
    public void FindMatch_PhraseNotPresent_ReturnsNull()
    {
        var match = PhraseChecker.FindMatch("Un messaggio del tutto innocuo.", [KnownPhrase]);

        Assert.Null(match);
    }

    [Fact]
    public void FindMatch_SearchesAcrossSubjectAndBodyConcatenation()
    {
        var subjectAndBody = "Oggetto qualsiasi\nÈ ancora manuale o l'avete già automatizzata?";

        var match = PhraseChecker.FindMatch(subjectAndBody, [KnownPhrase]);

        Assert.Equal(KnownPhrase, match);
    }

    [Fact]
    public void FindMatch_EmptyPhraseList_ReturnsNull()
    {
        var match = PhraseChecker.FindMatch("qualsiasi testo", []);

        Assert.Null(match);
    }

    [Fact]
    public void FindMatch_ReturnsFirstMatchingOriginalPhrase_NotNormalizedForm()
    {
        var match = PhraseChecker.FindMatch("contiene È ANCORA MANUALE o l'avete già automatizzata?", [KnownPhrase]);

        Assert.Equal(KnownPhrase, match); // la forma originale, non quella normalizzata in minuscolo
    }
}
