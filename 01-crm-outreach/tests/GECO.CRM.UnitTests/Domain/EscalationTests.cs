using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class EscalationTests
{
    private static Escalation CreateValid(string recommendedAction = "Non rispondere, escalare a un umano.") =>
        Escalation.Create(
            EscalationType.RispostaAmbigua, EscalationSeverity.Decisione,
            "La risposta è ostile o solo diretta?", "Il contatto ha scritto 'non mi interessa, basta scrivermi'.",
            recommendedAction);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EmptyRecommendedAction_Throws(string recommendedAction)
    {
        Assert.Throws<ArgumentException>(() => CreateValid(recommendedAction));
    }

    [Fact]
    public void Create_NullRecommendedAction_Throws()
    {
        Assert.ThrowsAny<ArgumentException>(() => CreateValid(null!));
    }

    [Fact]
    public void Create_StartsOpen()
    {
        var escalation = CreateValid();

        Assert.Equal(EscalationStatus.Aperta, escalation.Status);
        Assert.Null(escalation.Resolution);
        Assert.Null(escalation.ResolvedAt);
    }

    [Fact]
    public void Create_EmptyQuestionOrContext_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            Escalation.Create(EscalationType.SogliaMetrica, EscalationSeverity.Urgente, "", "contesto", "azione"));
        Assert.Throws<ArgumentException>(() =>
            Escalation.Create(EscalationType.SogliaMetrica, EscalationSeverity.Urgente, "domanda", "", "azione"));
    }

    [Fact]
    public void Resolve_SetsResolvedStateAndResolution()
    {
        var escalation = CreateValid();

        escalation.Resolve("Confermato: procedere con l'angolo carenza-personale.");

        Assert.Equal(EscalationStatus.Risolta, escalation.Status);
        Assert.Equal("Confermato: procedere con l'angolo carenza-personale.", escalation.Resolution);
        Assert.NotNull(escalation.ResolvedAt);
    }

    [Fact]
    public void Resolve_CalledTwice_Throws()
    {
        var escalation = CreateValid();
        escalation.Resolve("prima risoluzione");

        Assert.Throws<InvalidOperationException>(() => escalation.Resolve("seconda risoluzione"));
    }

    [Fact]
    public void Resolve_EmptyResolution_Throws()
    {
        var escalation = CreateValid();

        Assert.Throws<ArgumentException>(() => escalation.Resolve(""));
    }
}
