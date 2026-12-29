namespace GECO.CRM.Domain.Calibration;

/// <summary>Coppia (valore predetto, esito reale) da cui <see cref="CalibrationCalculator"/> deriva l'ECE.</summary>
public sealed record PredictionSample(Guid PredictionId, double PredictedValue, bool ActualOutcome, DateTime ResolvedAt);

/// <summary>Un bin dell'istogramma di calibrazione — predizioni raggruppate per intervallo, confrontate con la frequenza reale osservata.</summary>
public sealed record CalibrationBin(double LowerBound, double UpperBound, int SampleCount, double AveragePredicted, double ActualRate);

/// <summary>Esito del calcolo di calibrazione su un set di predizioni risolte.</summary>
public sealed record CalibrationMetrics(double Ece, int SampleCount, IReadOnlyList<CalibrationBin> Bins);
