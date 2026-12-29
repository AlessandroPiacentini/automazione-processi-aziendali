namespace GECO.Omni.Memory;

/// <summary>The semantic relationship type of a directed edge in the memory graph.</summary>
public enum EdgeType
{
    /// <summary>A depends on or presupposes B.</summary>
    Requires,

    /// <summary>A caused or triggered B.</summary>
    Causes,

    /// <summary>A and B assert conflicting facts.</summary>
    Contradicts,

    /// <summary>A is a more precise or updated version of B.</summary>
    Refines,

    /// <summary>A is an abstraction or generalisation of B.</summary>
    Generalizes,

    /// <summary>A is a concrete example or instantiation of B.</summary>
    Instantiates,

    /// <summary>Generic undirected association.</summary>
    RelatedTo,
}
