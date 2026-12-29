using System.Text.Json;

namespace GECO.Omni.Providers.Anthropic.Cli;

/// <summary>
/// One event of a streaming call (<c>--output-format stream-json</c>): one JSON line of the CLI's
/// stdout. The last event of a call is always the result one, with <see cref="Result"/> set — also
/// when the call failed, timed out or was cancelled.
/// </summary>
public sealed record ClaudeStreamEvent
{
    /// <summary>The CLI event type: <c>system</c>, <c>assistant</c>, <c>user</c>, <c>stream_event</c>, <c>result</c>.</summary>
    public required string Type { get; init; }

    /// <summary>The CLI event subtype, when present (e.g. <c>init</c>, <c>success</c>).</summary>
    public string? Subtype { get; init; }

    /// <summary>
    /// Text of this event: the text blocks of an <c>assistant</c> message, or the chunk of a partial
    /// <c>text_delta</c> (with <see cref="ClaudeCliCallOptions.IncludePartialMessages"/>).
    /// </summary>
    public string? Text { get; init; }

    /// <summary>The full CLI event, for what this record does not lift out. Default when synthesised (error).</summary>
    public JsonElement Raw { get; init; }

    /// <summary>The final response, recomposed as in a non-streaming call. Set only on the last event.</summary>
    public ClaudeResponse? Result { get; init; }
}
