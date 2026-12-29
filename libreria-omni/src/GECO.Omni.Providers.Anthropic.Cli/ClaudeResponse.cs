using System.Text.Json;

namespace GECO.Omni.Providers.Anthropic.Cli;

/// <summary>Result of a single Claude Code CLI invocation.</summary>
public sealed record ClaudeResponse
{
    /// <summary>The final assistant text reply, suitable to send to TTS.</summary>
    public required string Text { get; init; }

    /// <summary>Session id assigned by Claude Code (for future <c>--resume</c> scenarios).</summary>
    public string? SessionId { get; init; }

    /// <summary>Number of agent turns the CLI executed.</summary>
    public int NumTurns { get; init; }

    /// <summary>Total billed cost reported by the CLI, if available.</summary>
    public double? CostUsd { get; init; }

    /// <summary>Input tokens as reported by the CLI.</summary>
    public int? InputTokens { get; init; }

    /// <summary>Output tokens as reported by the CLI.</summary>
    public int? OutputTokens { get; init; }

    /// <summary>True when the CLI returned an error result.</summary>
    public bool IsError { get; init; }

    /// <summary>Raw stderr/diagnostic text when the CLI errored.</summary>
    public string? ErrorDetail { get; init; }

    /// <summary>
    /// The object validated against <see cref="ClaudeCliSettings.JsonSchema"/> (<c>structured_output</c>
    /// of the CLI result). Null when no schema was given or the CLI returned none.
    /// </summary>
    public JsonElement? StructuredOutput { get; init; }
}
