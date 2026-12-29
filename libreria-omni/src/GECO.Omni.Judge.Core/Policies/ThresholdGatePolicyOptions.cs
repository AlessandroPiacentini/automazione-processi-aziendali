namespace GECO.Omni.Judge.Core.Policies;

/// <summary>Configurazione di <see cref="ThresholdGatePolicy"/> (sezione <c>GECOOmniJudge:Policies:ThresholdGate</c>).</summary>
public sealed class ThresholdGatePolicyOptions
{
    /// <summary>Punteggio complessivo minimo sotto il quale il verdetto viene gated.</summary>
    public double MinimumScore { get; set; } = 0.5;
}
