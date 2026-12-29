namespace GECO.Omni.Memory;

/// <summary>
/// Controls how the write pipeline reacts when a contradiction is detected between a new
/// memory item and an existing item in the same scope.
/// </summary>
public enum ContradictionPolicy
{
    /// <summary>Proceed without checking for contradictions. Default — zero overhead.</summary>
    Ignore,

    /// <summary>
    /// Write the item and populate <see cref="MemoryWriteResult.DetectedContradictions"/>.
    /// The caller decides how to handle conflicting facts.
    /// </summary>
    ReportAndProceed,

    /// <summary>
    /// Write the item and automatically mark the older contradicting item as superseded.
    /// Uses the same supersedence mechanism as <see cref="WriteOutcome.Superseded"/>.
    /// </summary>
    AutoSupersede,

    /// <summary>
    /// Do not write: throw <see cref="MemoryContradictionException"/> so the caller can
    /// resolve the conflict (e.g. via human-in-the-loop).
    /// </summary>
    Block,
}
