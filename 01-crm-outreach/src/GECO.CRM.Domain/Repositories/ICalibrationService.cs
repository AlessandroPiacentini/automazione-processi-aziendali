using GECO.CRM.Domain.Calibration;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Repositories;

public interface ICalibrationService
{
    Task<CalibrationReport> GetCalibrationAsync(PredictionType predictionType, DateTime from, DateTime to, CancellationToken cancellationToken = default);
}

public sealed record CalibrationReport(PredictionType PredictionType, double Ece, double AverageBrierScore, int SampleCount, IReadOnlyList<CalibrationBin> Bins);
