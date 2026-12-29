namespace GECO.Omni.Providers.Anthropic.Cli;

public sealed record ClaudeCliSettings
{
    public const string SectionName = "GECOOmni:Providers:Anthropic:Cli";

    /// <summary>Path or command name to the Claude Code CLI executable.</summary>
    public string ClaudePath { get; set; } = "claude";

    /// <summary>
    /// Working directory used for the root session. Determines which CLAUDE.md files are autoloaded.
    /// When null/empty the client falls back to <see cref="Environment.CurrentDirectory"/> at runtime.
    /// </summary>
    public string? WorkspaceRoot { get; set; }

    /// <summary>Model override passed to the CLI via <c>--model</c>. Null = CLI default.</summary>
    public string? Model { get; set; }

    /// <summary>Per-invocation timeout in seconds.</summary>
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// When true, pass <c>--dangerously-skip-permissions</c>.
    /// </summary>
    public bool BypassPermissions { get; set; } = true;

    /// <summary>
    /// Extra CLI arguments appended verbatim, split on spaces. Cannot carry a value containing spaces
    /// or an empty argument: use <see cref="ExtraArguments"/> for those.
    /// </summary>
    public string? ExtraArgs { get; set; }

    /// <summary>Extra CLI arguments, each passed as one exact argument (spaces and empty values preserved).</summary>
    public string[]? ExtraArguments { get; set; }

    /// <summary>
    /// Replaces Claude Code's default system prompt (<c>--system-prompt</c>). Texts longer than
    /// <see cref="InlineSystemPromptMaxChars"/> are written to a temporary file and passed with
    /// <c>--system-prompt-file</c>, away from the Windows command-line limit.
    /// </summary>
    public string? SystemPrompt { get; set; }

    /// <summary>File replacing the default system prompt (<c>--system-prompt-file</c>). Ignored when <see cref="SystemPrompt"/> is set.</summary>
    public string? SystemPromptFile { get; set; }

    /// <summary>File appended to the system prompt (<c>--append-system-prompt-file</c>). Ignored when <see cref="AppendSystemPrompt"/> is set.</summary>
    public string? AppendSystemPromptFile { get; set; }

    /// <summary>Longest system prompt passed inline; longer ones go through a temporary file.</summary>
    public int InlineSystemPromptMaxChars { get; set; } = 8_000;

    /// <summary>
    /// JSON Schema the final answer must satisfy (<c>--json-schema</c>). The validated object is in
    /// <see cref="ClaudeResponse.StructuredOutput"/>.
    /// </summary>
    public string? JsonSchema { get; set; }

    /// <summary>
    /// Available built-in tools (<c>--tools</c>). Null leaves the CLI default; an empty array disables
    /// every tool (<c>--tools ""</c>), for a pure text/JSON generation call.
    /// </summary>
    public string[]? Tools { get; set; }

    /// <summary>When true, passes <c>--strict-mcp-config</c>: no MCP server except those in <see cref="McpConfigPath"/>.</summary>
    public bool StrictMcpConfig { get; set; }

    /// <summary>
    /// When true (default) sessions are tracked per working directory and resumed with <c>--resume</c>.
    /// When false every call is independent: <c>--no-session-persistence</c>, no resume, nothing tracked.
    /// </summary>
    public bool PersistSession { get; set; } = true;

    /// <summary>Spending cap per call (<c>--max-budget-usd</c>). Null = no cap.</summary>
    public decimal? MaxBudgetUsd { get; set; }

    /// <summary>Effort level (<c>--effort</c>). Null = CLI default.</summary>
    public string? Effort { get; set; }

    /// <summary>
    /// Absolute path to an <c>mcp.json</c> file passed to the CLI via <c>--mcp-config</c>.
    /// When null or the file does not exist, the flag is omitted.
    /// </summary>
    public string? McpConfigPath { get; set; }

    /// <summary>
    /// Tool patterns passed via repeated <c>--allowedTools</c> flags.
    /// </summary>
    public string[]? AllowedTools { get; set; }

    /// <summary>
    /// Text appended to Claude Code's default system prompt via <c>--append-system-prompt</c>.
    /// </summary>
    public string? AppendSystemPrompt { get; set; }

    /// <summary>
    /// Path to <c>bash.exe</c> injected as <c>CLAUDE_CODE_GIT_BASH_PATH</c> into the subprocess
    /// environment only. When null, auto-detection of common Git-for-Windows paths is attempted.
    /// </summary>
    public string? GitBashPath { get; set; }
}
