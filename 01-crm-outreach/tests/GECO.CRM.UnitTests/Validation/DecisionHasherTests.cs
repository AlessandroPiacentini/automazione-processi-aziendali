using GECO.CRM.Domain.Validation;

namespace GECO.CRM.UnitTests.Validation;

public class DecisionHasherTests
{
    private static string ComputeSample(string reasoning = "buon fit, annunci aperti da 4 mesi") =>
        DecisionHasher.ComputeHash(
            prevHash: "abc123",
            timestamp: new DateTime(2026, 8, 18, 9, 0, 0, DateTimeKind.Utc),
            decisionType: "ScoreCompany",
            target: "Azienda:11111111-1111-1111-1111-111111111111",
            chosen: "80",
            reasoning: reasoning,
            alternativesJson: null,
            sourcesJson: null,
            assumptions: null,
            confidence: 0.7,
            playbookVersion: "cqs@1",
            inputHash: "in",
            stateBeforeHash: "before",
            stateAfterHash: "after");

    [Fact]
    public void ComputeHash_IsDeterministic()
    {
        var first = ComputeSample();
        var second = ComputeSample();

        Assert.Equal(first, second);
    }

    [Fact]
    public void ComputeHash_ChangingOneByteOfReasoning_ChangesHash()
    {
        var original = ComputeSample("buon fit, annunci aperti da 4 mesi");
        var changed = ComputeSample("buon fit, annunci aperti da 5 mesi");

        Assert.NotEqual(original, changed);
    }

    [Fact]
    public void ComputeHash_ReturnsHexSha256()
    {
        var hash = ComputeSample();

        Assert.Equal(64, hash.Length);
        Assert.True(hash.All(c => Uri.IsHexDigit(c)));
    }

    [Fact]
    public void ComputeHash_DifferentPrevHash_ProducesDifferentHash()
    {
        var timestamp = new DateTime(2026, 8, 18, 9, 0, 0, DateTimeKind.Utc);
        var a = DecisionHasher.ComputeHash("prev-a", timestamp, "Skip", "Contact:1", "x", "reasoning", null, null, null, 0.5, "v1", "", "", "");
        var b = DecisionHasher.ComputeHash("prev-b", timestamp, "Skip", "Contact:1", "x", "reasoning", null, null, null, 0.5, "v1", "", "", "");

        Assert.NotEqual(a, b);
    }
}
