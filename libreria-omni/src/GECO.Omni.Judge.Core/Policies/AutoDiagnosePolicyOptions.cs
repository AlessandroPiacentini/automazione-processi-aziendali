using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Policies;

/// <summary>Configurazione di <see cref="AutoDiagnosePolicy"/> (sezione <c>GECOOmniJudge:Policies:AutoDiagnose</c>).</summary>
public sealed class AutoDiagnosePolicyOptions
{
    /// <summary>Severità minima (tra i finding del verdetto) per cui scattare una diagnosi automatica.</summary>
    public EvidenceSeverity MinSeverity { get; set; } = EvidenceSeverity.Error;

    /// <summary>Numero massimo di diagnosi automatiche per tenant, per finestra di un'ora (le diagnosi costano).</summary>
    public int MaxDiagnosesPerHour { get; set; } = 10;
}
