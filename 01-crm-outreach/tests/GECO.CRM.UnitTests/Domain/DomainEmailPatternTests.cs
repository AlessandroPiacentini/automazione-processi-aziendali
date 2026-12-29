using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class DomainEmailPatternTests
{
    [Fact]
    public void Create_LowercasesDomain()
    {
        var pattern = DomainEmailPattern.Create("Example.COM", EmailPatternType.NomePuntoCognome, 3, 0.6);

        Assert.Equal("example.com", pattern.Domain);
    }

    [Fact]
    public void Update_OverwritesInPlace_KeepsSameId()
    {
        var pattern = DomainEmailPattern.Create("example.com", EmailPatternType.Sconosciuto, 1, 0.0);
        var originalId = pattern.Id;

        pattern.Update(EmailPatternType.NomePuntoCognome, 3, 0.6);

        Assert.Equal(originalId, pattern.Id);
        Assert.Equal(EmailPatternType.NomePuntoCognome, pattern.Pattern);
        Assert.Equal(3, pattern.ConfirmedSamples);
        Assert.Equal(0.6, pattern.Confidence);
    }
}
