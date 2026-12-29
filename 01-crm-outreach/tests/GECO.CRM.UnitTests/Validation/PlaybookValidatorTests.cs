using GECO.CRM.Domain.Validation;

namespace GECO.CRM.UnitTests.Validation;

public class PlaybookValidatorTests
{
    private const string ValidContent = """
        {
          "fonti": [{"nome": "a"}, {"nome": "b"}],
          "angoli": [{"id": "1", "prova": "prova uno"}, {"id": "2", "prova": "prova due"}],
          "soglie": {"cap_giornaliero": 25},
          "vincoli_normativi": []
        }
        """;

    [Fact]
    public void ValidateForActivation_AllPrerequisitesMet_ReturnsEmpty()
    {
        var missing = PlaybookValidator.ValidateForActivation(ValidContent);

        Assert.Empty(missing);
    }

    [Fact]
    public void ValidateForActivation_LessThanTwoFonti_ReportsMissingFonti()
    {
        const string content = """
            {
              "fonti": [{"nome": "a"}],
              "angoli": [{"id": "1", "prova": "x"}, {"id": "2", "prova": "y"}],
              "soglie": {"cap_giornaliero": 25},
              "vincoli_normativi": []
            }
            """;

        var missing = PlaybookValidator.ValidateForActivation(content);

        Assert.Contains(missing, m => m.Contains("fonti"));
    }

    [Fact]
    public void ValidateForActivation_AngoloWithEmptyProva_NotCountedTowardsMinimum()
    {
        const string content = """
            {
              "fonti": [{"nome": "a"}, {"nome": "b"}],
              "angoli": [{"id": "1", "prova": "x"}, {"id": "2", "prova": "   "}],
              "soglie": {"cap_giornaliero": 25},
              "vincoli_normativi": []
            }
            """;

        var missing = PlaybookValidator.ValidateForActivation(content);

        Assert.Contains(missing, m => m.Contains("angoli"));
    }

    [Fact]
    public void ValidateForActivation_MissingSoglie_ReportsCaps()
    {
        const string content = """
            {
              "fonti": [{"nome": "a"}, {"nome": "b"}],
              "angoli": [{"id": "1", "prova": "x"}, {"id": "2", "prova": "y"}],
              "vincoli_normativi": []
            }
            """;

        var missing = PlaybookValidator.ValidateForActivation(content);

        Assert.Contains(missing, m => m.Contains("cap"));
    }

    [Fact]
    public void ValidateForActivation_MissingVincoliNormativi_ReportsIt()
    {
        const string content = """
            {
              "fonti": [{"nome": "a"}, {"nome": "b"}],
              "angoli": [{"id": "1", "prova": "x"}, {"id": "2", "prova": "y"}],
              "soglie": {"cap_giornaliero": 25}
            }
            """;

        var missing = PlaybookValidator.ValidateForActivation(content);

        Assert.Contains(missing, m => m.Contains("vincoli_normativi"));
    }

    [Fact]
    public void ValidateForActivation_VincoliNormativiPresentButEmpty_IsAccepted()
    {
        var missing = PlaybookValidator.ValidateForActivation(ValidContent);

        Assert.DoesNotContain(missing, m => m.Contains("vincoli_normativi"));
    }

    [Fact]
    public void ValidateForActivation_InvalidJson_ReturnsSingleExplanatoryMessage()
    {
        var missing = PlaybookValidator.ValidateForActivation("{ non e json valido");

        var message = Assert.Single(missing);
        Assert.Contains("JSON", message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void ValidateForActivation_EmptyContent_ReturnsSingleExplanatoryMessage(string? content)
    {
        var missing = PlaybookValidator.ValidateForActivation(content);

        Assert.Single(missing);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ non e json valido")]
    [InlineData("""{"soglie": {}}""")]
    [InlineData("""{"soglie": {"dossier_completo_solo_dopo_risposta": true}}""")]
    public void RequiresRispostaForDossierCompleto_MissingOrTrue_DefaultsToTrue(string? content)
    {
        Assert.True(PlaybookValidator.RequiresRispostaForDossierCompleto(content));
    }

    [Fact]
    public void RequiresRispostaForDossierCompleto_ExplicitlyFalse_ReturnsFalse()
    {
        const string content = """{"soglie": {"dossier_completo_solo_dopo_risposta": false}}""";

        Assert.False(PlaybookValidator.RequiresRispostaForDossierCompleto(content));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("""{"soglie": {}}""")]
    public void GetFitScoreMinimoPerDossierMedio_MissingOrMalformed_DefaultsTo60(string? content)
    {
        Assert.Equal(60, PlaybookValidator.GetFitScoreMinimoPerDossierMedio(content));
    }

    [Fact]
    public void GetFitScoreMinimoPerDossierMedio_ExplicitValue_IsRead()
    {
        const string content = """{"soglie": {"fit_score_minimo_per_dossier_medio": 75}}""";

        Assert.Equal(75, PlaybookValidator.GetFitScoreMinimoPerDossierMedio(content));
    }
}
