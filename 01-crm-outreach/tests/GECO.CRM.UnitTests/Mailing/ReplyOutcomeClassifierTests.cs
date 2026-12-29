using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Mailing;

namespace GECO.CRM.UnitTests.Mailing;

public class ReplyOutcomeClassifierTests
{
    [Theory]
    [InlineData("Interessante, sarei disponibile per una demo la prossima settimana", ActivityOutcome.Positiva)]
    [InlineData("Ok possiamo fissare un incontro", ActivityOutcome.Positiva)]
    [InlineData("Questo indirizzo non è più attivo, l'account è stato disabilitato", ActivityOutcome.NonRecapitabile)]
    [InlineData("No grazie, non siamo interessati", ActivityOutcome.Negativa)]
    [InlineData("Non sono io la persona giusta, gira a chi di competenza", ActivityOutcome.Referral)]
    [InlineData("Va bene, grazie per l'informazione", ActivityOutcome.Neutra)]
    public void Classify_MapsKeywordsToOutcome(string text, ActivityOutcome expected)
    {
        Assert.Equal(expected, ReplyOutcomeClassifier.Classify(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Classify_EmptyOrMissingText_ReturnsNull(string? text)
    {
        Assert.Null(ReplyOutcomeClassifier.Classify(text));
    }
}
