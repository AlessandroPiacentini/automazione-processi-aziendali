namespace GECO.Omni.Providers.Anthropic.Cli;

/// <summary>
/// Builds the argument list for a <c>claude</c> CLI invocation.
/// Extracted as a pure function for testability.
/// </summary>
public static class ClaudeCliArgBuilder
{
    /// <summary>
    /// Builds args with the prompt inline (for short prompts only).
    /// On Windows, very long prompts overflow the CreateProcessW cmdline limit (~32K chars).
    /// Use the overload without prompt and write to stdin instead.
    /// </summary>
    public static IReadOnlyList<string> Build(ClaudeCliSettings settings, string? resumeId, string prompt)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);

        var args = new List<string>(16)
        {
            "--print",
            prompt,
            "--output-format",
            "json",
        };

        AppendCommon(args, settings, resumeId);
        return args;
    }

    /// <summary>
    /// Builds args WITHOUT the prompt — caller writes it to stdin.
    /// Required for prompts exceeding the Windows cmdline limit.
    /// </summary>
    public static IReadOnlyList<string> Build(ClaudeCliSettings settings, string? resumeId)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var args = new List<string>(14)
        {
            "--print",
            "--output-format",
            "json",
        };

        AppendCommon(args, settings, resumeId);
        return args;
    }

    /// <summary>
    /// Builds args WITHOUT the prompt (written to stdin) for a streaming call:
    /// <c>--output-format stream-json --verbose</c>, one JSON event per stdout line.
    /// </summary>
    public static IReadOnlyList<string> BuildStreaming(ClaudeCliSettings settings, string? resumeId, bool includePartialMessages)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var args = new List<string>(16)
        {
            "--print",
            "--output-format",
            "stream-json",
            // stream-json con --print richiede --verbose: senza, il CLI rifiuta la combinazione.
            "--verbose",
        };
        if (includePartialMessages) args.Add("--include-partial-messages");

        AppendCommon(args, settings, resumeId);
        return args;
    }

    private static void AppendCommon(List<string> args, ClaudeCliSettings settings, string? resumeId)
    {
        if (!settings.PersistSession)
        {
            // Chiamata indipendente: niente sessione salvata e, di conseguenza, niente da riprendere.
            args.Add("--no-session-persistence");
        }
        else if (resumeId is not null)
        {
            args.Add("--resume");
            args.Add(resumeId);
        }

        if (settings.BypassPermissions)
            args.Add("--dangerously-skip-permissions");

        if (!string.IsNullOrWhiteSpace(settings.Model))
        {
            args.Add("--model");
            args.Add(settings.Model);
        }

        if (!string.IsNullOrWhiteSpace(settings.McpConfigPath))
        {
            args.Add("--mcp-config");
            args.Add(settings.McpConfigPath);
        }

        if (settings.AllowedTools is { Length: > 0 } tools)
        {
            foreach (var pattern in tools)
            {
                if (string.IsNullOrWhiteSpace(pattern)) continue;
                args.Add("--allowedTools");
                args.Add(pattern);
            }
        }

        if (settings.StrictMcpConfig)
            args.Add("--strict-mcp-config");

        if (settings.Tools is { } builtIn)
        {
            // Vuoto = nessuno strumento: l'argomento vuoto è il valore, ArgumentList lo passa come "".
            args.Add("--tools");
            args.Add(string.Join(',', builtIn.Where(t => !string.IsNullOrWhiteSpace(t))));
        }

        if (!string.IsNullOrWhiteSpace(settings.SystemPrompt))
        {
            args.Add("--system-prompt");
            args.Add(settings.SystemPrompt);
        }
        else if (!string.IsNullOrWhiteSpace(settings.SystemPromptFile))
        {
            args.Add("--system-prompt-file");
            args.Add(settings.SystemPromptFile);
        }

        if (!string.IsNullOrWhiteSpace(settings.AppendSystemPrompt))
        {
            args.Add("--append-system-prompt");
            args.Add(settings.AppendSystemPrompt);
        }
        else if (!string.IsNullOrWhiteSpace(settings.AppendSystemPromptFile))
        {
            args.Add("--append-system-prompt-file");
            args.Add(settings.AppendSystemPromptFile);
        }

        if (!string.IsNullOrWhiteSpace(settings.JsonSchema))
        {
            args.Add("--json-schema");
            args.Add(settings.JsonSchema);
        }

        if (settings.MaxBudgetUsd is decimal budget)
        {
            args.Add("--max-budget-usd");
            args.Add(budget.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(settings.Effort))
        {
            args.Add("--effort");
            args.Add(settings.Effort);
        }

        if (!string.IsNullOrWhiteSpace(settings.ExtraArgs))
        {
            foreach (var a in settings.ExtraArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                args.Add(a);
        }

        if (settings.ExtraArguments is { } exact)
            args.AddRange(exact);
    }
}
