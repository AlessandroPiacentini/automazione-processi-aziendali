using System.Diagnostics.Metrics;

namespace GECO.Omni.Judge.Core.Diagnostics;

/// <summary>
/// <see cref="Meter"/> interno del motore di giudizio. Judge.Telemetry espone una facade
/// pubblica (<c>JudgeMetrics</c>) con lo stesso <see cref="Name"/>/<see cref="Version"/>.
/// </summary>
internal static class JudgeCoreMetrics
{
    public const string Name = "GECO.Omni.Judge";
    public const string Version = "1.0.0";

    private static readonly Meter Meter = new(Name, Version);

    /// <summary>Numero di verdetti emessi, taggato per outcome/rubricId/judgeKind.</summary>
    public static readonly Counter<long> VerdictsByOutcome = Meter.CreateCounter<long>(
        "judge.verdicts", unit: "{verdict}", description: "Numero di verdetti emessi, per outcome.");

    /// <summary>Durata di un giudizio one-shot (validazione → policy incluse).</summary>
    public static readonly Histogram<double> JudgmentDurationMs = Meter.CreateHistogram<double>(
        "judge.duration", unit: "ms", description: "Durata di un giudizio one-shot, in millisecondi.");

    /// <summary>Stima token delle evidenze incluse nel prompt del judge.</summary>
    public static readonly Histogram<long> EvidenceTokens = Meter.CreateHistogram<long>(
        "judge.evidence_tokens", unit: "{token}", description: "Stima token delle evidenze incluse nel prompt.");

    /// <summary>Numero di decisioni di policy, taggato per azione (Retry/Gate/EscalateHuman/...).</summary>
    public static readonly Counter<long> PolicyActions = Meter.CreateCounter<long>(
        "judge.policy_actions", unit: "{action}", description: "Numero di decisioni di policy, per azione.");
}
