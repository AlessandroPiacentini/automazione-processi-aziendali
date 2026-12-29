using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class AgentDecisionTests
{
    private static AgentDecision CreateValid(
        DecisionType type = DecisionType.ScoreCompany, string outcome = "Applied", double confidence = 0.7,
        Guid? supersedesDecisionId = null, string prevHash = "") =>
        AgentDecision.Create(
            Guid.NewGuid(), 1, type, "Azienda:11111111-1111-1111-1111-111111111111", "80", outcome,
            "annunci aperti da 4 mesi", confidence, "cqs@1", prevHash, supersedesDecisionId: supersedesDecisionId);

    [Fact]
    public void Create_SetsHashAndPrevHash()
    {
        var decision = CreateValid(prevHash: "abc");

        Assert.Equal("abc", decision.PrevHash);
        Assert.Equal(64, decision.Hash.Length);
        Assert.NotEqual(decision.PrevHash, decision.Hash);
    }

    [Fact]
    public void Create_FirstDecisionEver_HasEmptyPrevHash()
    {
        var decision = CreateValid(prevHash: string.Empty);

        Assert.Equal(string.Empty, decision.PrevHash);
    }

    [Theory]
    [InlineData("applied")]
    [InlineData("Approvato")]
    [InlineData("")]
    public void Create_InvalidOutcome_Throws(string outcome)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValid(outcome: outcome));
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    public void Create_ConfidenceOutOfRange_Throws(double confidence)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValid(confidence: confidence));
    }

    [Fact]
    public void Create_CorrectionWithoutSupersedes_Throws()
    {
        Assert.Throws<ArgumentException>(() => CreateValid(type: DecisionType.Correction, supersedesDecisionId: null));
    }

    [Fact]
    public void Create_NonCorrectionWithSupersedes_Throws()
    {
        Assert.Throws<ArgumentException>(() => CreateValid(type: DecisionType.ScoreCompany, supersedesDecisionId: Guid.NewGuid()));
    }

    [Fact]
    public void Create_CorrectionWithSupersedes_Succeeds()
    {
        var decision = CreateValid(type: DecisionType.Correction, supersedesDecisionId: Guid.NewGuid());

        Assert.Equal(DecisionType.Correction, decision.DecisionType);
        Assert.NotNull(decision.SupersedesDecisionId);
    }

    [Fact]
    public void Create_EmptyTarget_Throws()
    {
        Assert.Throws<ArgumentException>(() => AgentDecision.Create(
            Guid.NewGuid(), 1, DecisionType.Skip, "", "chosen", "Applied", "motivo", 0.5, "cqs@1", string.Empty));
    }

    [Fact]
    public void Create_EmptyReasoning_Throws()
    {
        Assert.Throws<ArgumentException>(() => AgentDecision.Create(
            Guid.NewGuid(), 1, DecisionType.Skip, "Contact:1", "chosen", "Applied", "", 0.5, "cqs@1", string.Empty));
    }

    [Fact]
    public void Create_EmptyPlaybookVersion_Throws()
    {
        Assert.Throws<ArgumentException>(() => AgentDecision.Create(
            Guid.NewGuid(), 1, DecisionType.Skip, "Contact:1", "chosen", "Applied", "motivo", 0.5, "", string.Empty));
    }
}
