using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Cosa un agente si aspettava, per essere confrontato con cosa è successo davvero — il pezzo che rende "il sistema sta imparando" un numero
/// (calibrazione) invece di una sensazione.
/// </summary>
public class Prediction
{
    public Guid Id { get; private set; }
    public Guid DecisionId { get; private set; }
    public PredictionType PredictionType { get; private set; }
    /// <summary>0-1.</summary>
    public double PredictedValue { get; private set; }
    public string? PredictedOutcome { get; private set; }
    /// <summary>Entro quando si verifica.</summary>
    public DateTime HorizonAt { get; private set; }
    /// <summary>Null finché l'orizzonte non scade e il resolver non la risolve.</summary>
    public bool? ActualOutcome { get; private set; }
    public DateTime? ResolvedAt { get; private set; }
    public double? BrierScore { get; private set; }

    private Prediction()
    {
    }

    public static Prediction Create(Guid decisionId, PredictionType predictionType, double predictedValue, DateTime horizonAt, string? predictedOutcome = null)
    {
        if (predictedValue is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(predictedValue), predictedValue, "predictedValue deve essere tra 0 e 1.");
        }

        return new Prediction
        {
            Id = Guid.NewGuid(),
            DecisionId = decisionId,
            PredictionType = predictionType,
            PredictedValue = predictedValue,
            PredictedOutcome = predictedOutcome,
            HorizonAt = horizonAt
        };
    }

    /// <summary>Non ri-risolvibile: una predizione si verifica una volta sola.</summary>
    public void Resolve(bool actual)
    {
        if (ActualOutcome is not null)
        {
            throw new InvalidOperationException("Questa predizione è già stata risolta.");
        }

        ActualOutcome = actual;
        ResolvedAt = DateTime.UtcNow;
        BrierScore = Math.Pow(PredictedValue - (actual ? 1.0 : 0.0), 2);
    }
}
