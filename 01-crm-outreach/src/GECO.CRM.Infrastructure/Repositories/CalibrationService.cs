using GECO.CRM.Domain.Calibration;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;

namespace GECO.CRM.Infrastructure.Repositories;

public class CalibrationService(IPredictionRepository predictionRepository) : ICalibrationService
{
    public async Task<CalibrationReport> GetCalibrationAsync(PredictionType predictionType, DateTime from, DateTime to, CancellationToken cancellationToken = default)
    {
        var resolved = await predictionRepository.GetResolvedAsync(predictionType, from, to, cancellationToken);

        var samples = resolved
            .Select(p => new PredictionSample(p.Id, p.PredictedValue, p.ActualOutcome!.Value, p.ResolvedAt!.Value))
            .ToList();
        var metrics = CalibrationCalculator.Compute(samples);
        var averageBrier = resolved.Count > 0 ? resolved.Average(p => p.BrierScore ?? 0.0) : 0.0;

        return new CalibrationReport(predictionType, metrics.Ece, averageBrier, metrics.SampleCount, metrics.Bins);
    }
}
