namespace GECO.Omni.Memory;

/// <summary>
/// Thrown by the write pipeline when <see cref="ContradictionPolicy.Block"/> is active
/// and a contradiction is detected for the incoming item.
/// </summary>
public sealed class MemoryContradictionException : Exception
{
    /// <summary>The contradictions that prevented the write.</summary>
    public IReadOnlyList<ContradictionPair> Contradictions { get; }

    /// <summary>Initialises a new instance with the detected contradiction pairs.</summary>
    public MemoryContradictionException(IReadOnlyList<ContradictionPair> contradictions)
        : base($"Write blocked: {contradictions.Count} contradiction(s) detected.")
    {
        Contradictions = contradictions;
    }
}
