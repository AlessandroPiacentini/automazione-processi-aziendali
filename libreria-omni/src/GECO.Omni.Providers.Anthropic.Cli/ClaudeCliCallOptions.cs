namespace GECO.Omni.Providers.Anthropic.Cli;

/// <summary>
/// Per-call overrides of <see cref="ClaudeCliSettings"/>: what changes from one request to the next
/// (schema, system prompt, tool set, budget) without reconfiguring the client. A null member keeps
/// the configured value.
/// </summary>
public sealed record ClaudeCliCallOptions
{
    /// <summary>Replaces Claude Code's default system prompt. Long texts are passed through a temporary file.</summary>
    public string? SystemPrompt { get; init; }

    /// <summary>Appended to the system prompt. Long texts are passed through a temporary file.</summary>
    public string? AppendSystemPrompt { get; init; }

    /// <summary>JSON Schema the final answer must satisfy; read the result from <see cref="ClaudeResponse.StructuredOutput"/>.</summary>
    public string? JsonSchema { get; init; }

    /// <summary>Available built-in tools; an empty array disables them all (<c>--tools ""</c>).</summary>
    public string[]? Tools { get; init; }

    /// <summary>When true, no MCP server is loaded except those in <see cref="ClaudeCliSettings.McpConfigPath"/>.</summary>
    public bool? StrictMcpConfig { get; init; }

    /// <summary>When false, the call is independent: <c>--no-session-persistence</c>, no <c>--resume</c>, nothing tracked.</summary>
    public bool? PersistSession { get; init; }

    /// <summary>Passes <c>--dangerously-skip-permissions</c> when true.</summary>
    public bool? BypassPermissions { get; init; }

    /// <summary>Spending cap for the call (<c>--max-budget-usd</c>).</summary>
    public decimal? MaxBudgetUsd { get; init; }

    /// <summary>Effort level (<c>--effort</c>).</summary>
    public string? Effort { get; init; }

    /// <summary>Model override (<c>--model</c>).</summary>
    public string? Model { get; init; }

    /// <summary>Timeout of this call in seconds.</summary>
    public int? TimeoutSeconds { get; init; }

    /// <summary>Extra arguments, each passed as one exact argument (spaces and empty values preserved).</summary>
    public string[]? ExtraArguments { get; init; }

    /// <summary>Streaming only: also emit partial message chunks (<c>--include-partial-messages</c>).</summary>
    public bool IncludePartialMessages { get; init; }

    /// <summary>The configured settings with these overrides applied.</summary>
    public ClaudeCliSettings ApplyTo(ClaudeCliSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings with
        {
            // Un prompt di sistema per la chiamata sostituisce anche un eventuale file configurato.
            SystemPrompt = SystemPrompt ?? settings.SystemPrompt,
            SystemPromptFile = SystemPrompt is null ? settings.SystemPromptFile : null,
            AppendSystemPrompt = AppendSystemPrompt ?? settings.AppendSystemPrompt,
            AppendSystemPromptFile = AppendSystemPrompt is null ? settings.AppendSystemPromptFile : null,
            JsonSchema = JsonSchema ?? settings.JsonSchema,
            Tools = Tools ?? settings.Tools,
            StrictMcpConfig = StrictMcpConfig ?? settings.StrictMcpConfig,
            PersistSession = PersistSession ?? settings.PersistSession,
            BypassPermissions = BypassPermissions ?? settings.BypassPermissions,
            MaxBudgetUsd = MaxBudgetUsd ?? settings.MaxBudgetUsd,
            Effort = Effort ?? settings.Effort,
            Model = Model ?? settings.Model,
            TimeoutSeconds = TimeoutSeconds ?? settings.TimeoutSeconds,
            ExtraArguments = ExtraArguments ?? settings.ExtraArguments,
        };
    }
}
