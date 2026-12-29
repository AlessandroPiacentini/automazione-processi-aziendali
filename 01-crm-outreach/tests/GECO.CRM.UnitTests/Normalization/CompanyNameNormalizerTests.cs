using GECO.CRM.Domain.Normalization;

namespace GECO.CRM.UnitTests.Normalization;

public class CompanyNameNormalizerTests
{
    [Theory]
    [InlineData("Spedizioni Adriatiche S.r.l.")]
    [InlineData("SPEDIZIONI ADRIATICHE SRL")]
    [InlineData("spedizioni adriatiche")]
    [InlineData("  Spedizioni   Adriatiche  ")]
    public void Normalize_EquivalentForms_ProduceSameResult(string company)
    {
        Assert.Equal("spedizioni adriatiche", CompanyNameNormalizer.Normalize(company));
    }

    [Theory]
    [InlineData("Rossi S.p.A.", "rossi")]
    [InlineData("Rossi SPA", "rossi")]
    [InlineData("Bianchi S.n.c.", "bianchi")]
    [InlineData("Bianchi SNC", "bianchi")]
    [InlineData("Verdi S.a.s.", "verdi")]
    [InlineData("Verdi SAS", "verdi")]
    [InlineData("Neri S.r.l.s.", "neri")]
    [InlineData("Neri SRLS", "neri")]
    [InlineData("Cooperativa Società Agricola", "cooperativa agricola")]
    public void Normalize_StripsLegalForms(string company, string expected)
    {
        Assert.Equal(expected, CompanyNameNormalizer.Normalize(company));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Normalize_EmptyOrNull_ReturnsEmptyString(string? company)
    {
        Assert.Equal(string.Empty, CompanyNameNormalizer.Normalize(company));
    }

    [Fact]
    public void Normalize_DoesNotStripLegalFormAsSubstringOfAnotherWord()
    {
        // "Srlxxx" non è "srl": la forma societaria va rimossa solo come parola intera.
        Assert.Equal("srlxxx", CompanyNameNormalizer.Normalize("Srlxxx"));
    }
}
