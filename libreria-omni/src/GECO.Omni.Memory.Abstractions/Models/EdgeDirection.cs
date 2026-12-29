namespace GECO.Omni.Memory;

/// <summary>Direction of traversal when querying edges in the memory graph.</summary>
public enum EdgeDirection
{
    /// <summary>Only edges where the queried item is the source (<c>from_id</c>).</summary>
    Outgoing,

    /// <summary>Only edges where the queried item is the target (<c>to_id</c>).</summary>
    Incoming,

    /// <summary>Both outgoing and incoming edges.</summary>
    Both,
}
