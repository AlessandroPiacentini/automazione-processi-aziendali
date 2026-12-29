namespace GECO.Omni.Memory;

/// <summary>
/// Scores the degree of contradiction between two memory contents.
/// <para>
/// Two implementations are available:
/// <list type="bullet">
///   <item><description><c>NegationHeuristicClassifier</c> in <c>Memory.Core</c> — regex-based, zero LLM cost.</description></item>
///   <item><description><c>LlmContradictionClassifier</c> in <c>Memory.Consolidation</c> — LLM-based, higher accuracy.</description></item>
/// </list>
/// </para>
/// </summary>
public interface IContradictionClassifier
{
    /// <summary>
    /// Returns a contradiction score in [0, 1].
    /// A score above the configured threshold (default 0.65) is treated as a contradiction.
    /// </summary>
    /// <param name="incoming">Content of the item being written.</param>
    /// <param name="existing">Content of the candidate existing item.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<float> ScoreAsync(MemoryContent incoming, MemoryContent existing, CancellationToken ct = default);
}
