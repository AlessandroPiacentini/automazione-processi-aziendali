using GECO.CRM.Domain.EmailPatterns;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class EmailPatternMatcherTests
{
    [Fact]
    public void Detect_NomePuntoCognome_Matches()
    {
        var pattern = EmailPatternMatcher.Detect("Mario Rossi", "mario.rossi");

        Assert.Equal(EmailPatternType.NomePuntoCognome, pattern);
    }

    [Theory]
    [InlineData("mariorossi", EmailPatternType.NomeCognome)]
    [InlineData("rossimario", EmailPatternType.CognomeNome)]
    [InlineData("mrossi", EmailPatternType.NCognome)]
    [InlineData("mario", EmailPatternType.Nome)]
    [InlineData("mr", EmailPatternType.Iniziali)]
    public void Detect_EachPatternForm_MatchesCorrectly(string localPart, EmailPatternType expected)
    {
        var pattern = EmailPatternMatcher.Detect("Mario Rossi", localPart);

        Assert.Equal(expected, pattern);
    }

    [Fact]
    public void Detect_LocalPartMatchesNoKnownForm_ReturnsNull()
    {
        var pattern = EmailPatternMatcher.Detect("Mario Rossi", "qualcosa.di.diverso");

        Assert.Null(pattern);
    }

    [Fact]
    public void Detect_SingleWordName_ReturnsNull_NoCognome()
    {
        var pattern = EmailPatternMatcher.Detect("Cher", "cher");

        Assert.Null(pattern);
    }

    [Fact]
    public void Deduce_NicoloDAngelo_NomePuntoCognome_ProducesExpectedLocalPart()
    {
        var localPart = EmailPatternMatcher.Deduce("Nicolò D'Angelo", EmailPatternType.NomePuntoCognome);

        Assert.Equal("nicolo.dangelo", localPart);
    }

    [Fact]
    public void Deduce_CompoundSurname_ConcatenatesWithoutSpace()
    {
        var localPart = EmailPatternMatcher.Deduce("Mario De Luca", EmailPatternType.NomePuntoCognome);

        Assert.Equal("mario.deluca", localPart);
    }

    [Fact]
    public void DetectThenDeduce_RoundTrips_ForEveryPatternType()
    {
        EmailPatternType[] patterns =
        [
            EmailPatternType.NomePuntoCognome, EmailPatternType.NomeCognome, EmailPatternType.CognomeNome,
            EmailPatternType.NCognome, EmailPatternType.Iniziali, EmailPatternType.Nome
        ];

        foreach (var pattern in patterns)
        {
            var localPart = EmailPatternMatcher.Deduce("Anna Verdi", pattern);
            Assert.NotNull(localPart);
            Assert.Equal(pattern, EmailPatternMatcher.Detect("Anna Verdi", localPart!));
        }
    }

    [Fact]
    public void DetermineConsensus_ThreeAgreeingSamples_ReturnsPatternWithHighConfidence()
    {
        var (pattern, confidence) = EmailPatternMatcher.DetermineConsensus(
            [EmailPatternType.NomePuntoCognome, EmailPatternType.NomePuntoCognome, EmailPatternType.NomePuntoCognome]);

        Assert.Equal(EmailPatternType.NomePuntoCognome, pattern);
        Assert.True(confidence > 0.5, $"Confidenza attesa alta, ottenuta {confidence}.");
    }

    [Fact]
    public void DetermineConsensus_TwoDisagreeingSamples_ReturnsSconosciuto()
    {
        var (pattern, confidence) = EmailPatternMatcher.DetermineConsensus(
            [EmailPatternType.NomePuntoCognome, EmailPatternType.NCognome]);

        Assert.Equal(EmailPatternType.Sconosciuto, pattern);
        Assert.Equal(0.0, confidence);
    }

    [Fact]
    public void DetermineConsensus_OnlyOneSample_ReturnsSconosciuto_BelowMinimum()
    {
        var (pattern, _) = EmailPatternMatcher.DetermineConsensus([EmailPatternType.NomePuntoCognome]);

        Assert.Equal(EmailPatternType.Sconosciuto, pattern);
    }

    [Fact]
    public void DetermineConsensus_NoSamples_ReturnsSconosciuto()
    {
        var (pattern, confidence) = EmailPatternMatcher.DetermineConsensus([]);

        Assert.Equal(EmailPatternType.Sconosciuto, pattern);
        Assert.Equal(0.0, confidence);
    }
}
