using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Policies;

/// <summary>Configurazione di <see cref="CriterionSeverityAlertPolicy"/> (sezione <c>GECOOmniJudge:Policies:CriterionSeverityAlert</c>).</summary>
public sealed class CriterionSeverityAlertPolicyOptions
{
    /// <summary>Regole di alert. Nessuna regola configurata ⇒ la policy non genera mai un alert.</summary>
    public List<SeverityAlertRule> Rules { get; set; } = [];
}

/// <summary>Regola: alert se un finding con <c>CriterionId</c> a prefisso <see cref="CriterionPrefix"/> ha severità ≥ <see cref="MinSeverity"/>.</summary>
public sealed class SeverityAlertRule
{
    /// <summary>Prefisso del <c>CriterionId</c> da sorvegliare, es. "security.".</summary>
    public string CriterionPrefix { get; set; } = "";

    /// <summary>Severità minima del finding che fa scattare l'alert.</summary>
    public EvidenceSeverity MinSeverity { get; set; } = EvidenceSeverity.Error;
}
