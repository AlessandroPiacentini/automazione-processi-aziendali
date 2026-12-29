using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class PredictionTests
{
    private static Prediction CreateValid(double predictedValue = 0.5) =>
        Prediction.Create(Guid.NewGuid(), PredictionType.ReplyProbability, predictedValue, DateTime.UtcNow.AddDays(7));

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void Create_PredictedValueOutOfRange_Throws(double predictedValue)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValid(predictedValue));
    }

    [Fact]
    public void Create_StartsUnresolved()
    {
        var prediction = CreateValid();

        Assert.Null(prediction.ActualOutcome);
        Assert.Null(prediction.ResolvedAt);
        Assert.Null(prediction.BrierScore);
    }

    [Fact]
    public void Resolve_PredictedHighActualTrue_BrierScoreIsSmall()
    {
        var prediction = CreateValid(0.8);

        prediction.Resolve(true);

        Assert.Equal(0.04, prediction.BrierScore!.Value, precision: 10);
    }

    [Fact]
    public void Resolve_PredictedLowActualFalse_BrierScoreIsSmall()
    {
        var prediction = CreateValid(0.3);

        prediction.Resolve(false);

        Assert.Equal(0.09, prediction.BrierScore!.Value, precision: 10);
    }

    [Fact]
    public void Resolve_SetsActualOutcomeAndResolvedAt()
    {
        var prediction = CreateValid();

        prediction.Resolve(true);

        Assert.True(prediction.ActualOutcome);
        Assert.NotNull(prediction.ResolvedAt);
    }

    [Fact]
    public void Resolve_CalledTwice_Throws()
    {
        var prediction = CreateValid();
        prediction.Resolve(true);

        Assert.Throws<InvalidOperationException>(() => prediction.Resolve(false));
    }
}
