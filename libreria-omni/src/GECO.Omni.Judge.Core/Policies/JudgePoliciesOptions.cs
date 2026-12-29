namespace GECO.Omni.Judge.Core.Policies;

/// <summary>Configurazione delle policy di base (sezione <c>GECOOmniJudge:Policies</c>).</summary>
public sealed class JudgePoliciesOptions
{
    /// <summary>Configurazione di <see cref="ThresholdGatePolicy"/>.</summary>
    public ThresholdGatePolicyOptions ThresholdGate { get; set; } = new();

    /// <summary>Configurazione di <see cref="CriterionSeverityAlertPolicy"/>.</summary>
    public CriterionSeverityAlertPolicyOptions CriterionSeverityAlert { get; set; } = new();

    /// <summary>Configurazione di <see cref="AutoDiagnosePolicy"/>.</summary>
    public AutoDiagnosePolicyOptions AutoDiagnose { get; set; } = new();
}
