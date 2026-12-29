namespace GECO.Omni.Memory;

/// <summary>
/// Base polymorphic hierarchy for memory content.
/// V1 implements only <see cref="TextMemoryContent"/>.
/// Future versions may add ImageMemoryContent, AudioMemoryContent, etc.
/// </summary>
public abstract record MemoryContent
{
    /// <summary>Discriminator used in JSON serialization.</summary>
    public abstract string ContentType { get; }
}

/// <summary>Plain text memory content. The only content type supported in V1.</summary>
/// <param name="Text">The textual content to store or embed.</param>
public sealed record TextMemoryContent(string Text) : MemoryContent
{
    /// <inheritdoc/>
    public override string ContentType => "text";
}
