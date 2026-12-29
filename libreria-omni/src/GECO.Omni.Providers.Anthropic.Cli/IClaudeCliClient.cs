namespace GECO.Omni.Providers.Anthropic.Cli;

/// <summary>
/// Thin wrapper around the <c>claude</c> CLI in headless mode. Keeps a conversational session
/// alive across calls (via <c>--resume</c>) so the cached CLAUDE.md hierarchy is reused and
/// the assistant retains context between voice turns.
/// </summary>
public interface IClaudeCliClient
{
    /// <summary>
    /// Sends a prompt to Claude Code using the root session (workspace root as cwd).
    /// The first call starts a fresh session; subsequent calls reuse it via <c>--resume</c>.
    /// </summary>
    Task<ClaudeResponse> AskAsync(string prompt, CancellationToken ct = default);

    /// <summary>
    /// Sends a prompt to Claude Code in a specific working directory. Useful for client/project
    /// sub-nodes where the cwd determines which CLAUDE.md files are autoloaded. Sessions for
    /// different cwds are tracked independently.
    /// </summary>
    Task<ClaudeResponse> AskInAsync(string cwd, string prompt, CancellationToken ct = default);

    /// <summary>
    /// Discards any tracked session so the next call starts fresh (no <c>--resume</c>).
    /// </summary>
    void ResetSession(string? cwd = null);

    /// <summary>
    /// Like <see cref="AskAsync(string, CancellationToken)"/>, with per-call overrides (JSON schema,
    /// system prompt, tools, session persistence, budget).
    /// </summary>
    /// <remarks>
    /// Default implementation for implementers written before this member existed: without options
    /// it delegates to the original method; with options it is not supported.
    /// </remarks>
    Task<ClaudeResponse> AskAsync(string prompt, ClaudeCliCallOptions? options, CancellationToken ct = default) =>
        options is null ? AskAsync(prompt, ct) : throw new NotSupportedException($"{GetType().Name} does not support per-call options.");

    /// <summary>Like <see cref="AskInAsync(string, string, CancellationToken)"/>, with per-call overrides.</summary>
    Task<ClaudeResponse> AskInAsync(string cwd, string prompt, ClaudeCliCallOptions? options, CancellationToken ct = default) =>
        options is null ? AskInAsync(cwd, prompt, ct) : throw new NotSupportedException($"{GetType().Name} does not support per-call options.");

    /// <summary>
    /// Streams the progress of a call (<c>--output-format stream-json</c>) in the working directory
    /// given (null = workspace root). The last event carries the final <see cref="ClaudeResponse"/>.
    /// </summary>
    IAsyncEnumerable<ClaudeStreamEvent> StreamAsync(string? cwd, string prompt, ClaudeCliCallOptions? options = null, CancellationToken ct = default) =>
        throw new NotSupportedException($"{GetType().Name} does not support streaming.");
}
