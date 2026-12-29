using GECO.CRM.Domain.Calibration;

namespace GECO.CRM.UnitTests.Calibration;

public class CalibrationCalculatorTests
{
    private static PredictionSample Sample(double predicted, bool actual) =>
        new(Guid.NewGuid(), predicted, actual, DateTime.UtcNow);

    [Fact]
    public void Compute_NoSamples_ReturnsZero()
    {
        var metrics = CalibrationCalculator.Compute([]);

        Assert.Equal(0, metrics.Ece);
        Assert.Equal(0, metrics.SampleCount);
        Assert.Empty(metrics.Bins);
    }

    [Fact]
    public void Compute_PerfectlyCalibratedSet_EceIsNearZero()
    {
        // 10 predizioni a 0.9, esattamente 9 vere (90%) -> |0.9 - 0.9| = 0 in quel bin.
        List<PredictionSample> samples = [.. Enumerable.Range(0, 10).Select(i => Sample(0.9, i < 9))];

        var metrics = CalibrationCalculator.Compute(samples, binCount: 10);

        Assert.Equal(0.0, metrics.Ece, precision: 6);
        Assert.Equal(10, metrics.SampleCount);
    }

    [Fact]
    public void Compute_SystematicallyOverconfidentSet_EceAboveThreshold()
    {
        // 10 predizioni a 0.95 ma solo 1 vera (10%) -> forte scarto in quel bin.
        List<PredictionSample> samples = [.. Enumerable.Range(0, 10).Select(i => Sample(0.95, i < 1))];

        var metrics = CalibrationCalculator.Compute(samples, binCount: 10);

        Assert.True(metrics.Ece > 0.2, $"ECE atteso > 0.2 per overconfidence marcata, ottenuto {metrics.Ece}");
    }

    [Fact]
    public void Compute_ReportsPerBinDetail()
    {
        List<PredictionSample> samples =
        [
            Sample(0.05, false),
            Sample(0.95, true),
        ];

        var metrics = CalibrationCalculator.Compute(samples, binCount: 10);

        Assert.Equal(10, metrics.Bins.Count);
        Assert.Equal(1, metrics.Bins[0].SampleCount);
        Assert.Equal(0.0, metrics.Bins[0].ActualRate);
        Assert.Equal(1, metrics.Bins[9].SampleCount);
        Assert.Equal(1.0, metrics.Bins[9].ActualRate);
    }

    [Fact]
    public void Compute_InvalidBinCount_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CalibrationCalculator.Compute([Sample(0.5, true)], binCount: 0));
    }
}
