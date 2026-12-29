namespace GECO.CRM.Domain.Calibration;

/// <summary>
/// Calcolo puro dell'Expected Calibration Error (ECE): quanto la probabilità prevista si discosta
/// dalla frequenza osservata. Binning a larghezza fissa su [0,1],
/// <c>ECE = Σ_b (n_b / N) · |tasso_reale_b − media_predetta_b|</c> (Guo et al. 2017).
/// </summary>
public static class CalibrationCalculator
{
    public static CalibrationMetrics Compute(IReadOnlyList<PredictionSample> samples, int binCount = 10)
    {
        if (binCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(binCount), binCount, "Il numero di bin deve essere almeno 1.");
        }

        if (samples.Count == 0)
        {
            return new CalibrationMetrics(Ece: 0.0, SampleCount: 0, Bins: []);
        }

        var buckets = new List<PredictionSample>[binCount];
        for (var i = 0; i < binCount; i++)
        {
            buckets[i] = [];
        }

        foreach (var sample in samples)
        {
            var clamped = Math.Clamp(sample.PredictedValue, 0.0, 1.0);
            var binIndex = Math.Min(binCount - 1, (int)(clamped * binCount));
            buckets[binIndex].Add(sample);
        }

        var bins = new List<CalibrationBin>(binCount);
        var weightedAbsError = 0.0;
        var total = samples.Count;

        for (var i = 0; i < binCount; i++)
        {
            var bucket = buckets[i];
            var lower = (double)i / binCount;
            var upper = (double)(i + 1) / binCount;

            if (bucket.Count == 0)
            {
                bins.Add(new CalibrationBin(lower, upper, 0, AveragePredicted: 0.0, ActualRate: 0.0));
                continue;
            }

            var avgPredicted = bucket.Average(s => s.PredictedValue);
            var actualRate = bucket.Count(s => s.ActualOutcome) / (double)bucket.Count;
            bins.Add(new CalibrationBin(lower, upper, bucket.Count, avgPredicted, actualRate));

            weightedAbsError += (bucket.Count / (double)total) * Math.Abs(actualRate - avgPredicted);
        }

        return new CalibrationMetrics(Ece: weightedAbsError, SampleCount: total, Bins: bins);
    }
}
