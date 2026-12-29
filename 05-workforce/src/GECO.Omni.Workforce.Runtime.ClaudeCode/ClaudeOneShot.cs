using GECO.Omni.Providers.Anthropic.Cli;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Workforce.Runtime.ClaudeCode;

/// <summary>L'esito di una chiamata una tantum a Claude Code senza tool.</summary>
/// <param name="Text">Il testo prodotto, o null se la chiamata è fallita.</param>
/// <param name="Usage">I token usati.</param>
public sealed record OneShotResult(string? Text, TokenUsage Usage);

/// <summary>
/// Una chiamata a Claude Code <b>senza alcun tool</b>, senza impostazioni di progetto o utente, senza server MCP e senza sessione persistita: serve a ciò che deve solo ragionare su un testo
/// (valutare, simulare un agente in sandbox). Non può agire: nulla di ciò che il testo dice può avere effetti.
/// </summary>
public static class ClaudeOneShot
{
    /// <summary>Esegue la chiamata.</summary>
    /// <param name="options">Il percorso di <c>claude</c>.</param>
    /// <param name="workDirectory">Una cartella di lavoro neutra.</param>
    /// <param name="prompt">Il prompt.</param>
    /// <param name="model">L'alias del modello.</param>
    /// <param name="systemPromptFile">Un file di istruzioni di sistema da aggiungere (opzionale).</param>
    /// <param name="timeoutSeconds">Il tempo massimo.</param>
    /// <param name="logger">Il registro.</param>
    /// <param name="ct">Annullamento.</param>
    /// <param name="clientFactory">Un client sostituibile (test).</param>
    public static async Task<OneShotResult> RunAsync(ClaudeCodeRuntimeOptions options, string workDirectory, string prompt, string model, string? systemPromptFile = null, int timeoutSeconds = 120,
        ILogger? logger = null, CancellationToken ct = default, Func<ClaudeCliSettings, IClaudeCliClient>? clientFactory = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(workDirectory);
        Directory.CreateDirectory(workDirectory);
        var extra = new List<string> { "--setting-sources", string.Empty, "--disable-slash-commands", "--permission-mode", "dontAsk", "--no-chrome" };
        if (systemPromptFile is not null)
        {
            extra.Add("--append-system-prompt-file");
            extra.Add(systemPromptFile);
        }
        var settings = new ClaudeCliSettings
        {
            ClaudePath = options.ClaudePath,
            Model = model,
            TimeoutSeconds = timeoutSeconds,
            BypassPermissions = false,
            PersistSession = false,
            StrictMcpConfig = true,
            Tools = [],
            ExtraArguments = [.. extra],
        };
        try
        {
            var client = (clientFactory ?? (s => new ClaudeCliClient(s)))(settings);
            await foreach (var ev in client.StreamAsync(workDirectory, prompt, null, ct).WithCancellation(ct))
            {
                foreach (var translated in ClaudeCodeStreamTranslator.Translate(ev))
                {
                    if (translated is AgentRunCompleted { Result.IsError: false } done)
                        return new OneShotResult(done.Result.Text, done.Result.Usage);
                    if (translated is AgentRunCompleted failed)
                        return new OneShotResult(null, failed.Result.Usage);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning("Chiamata a Claude non riuscita: {Error}", ex.GetType().Name);
        }
        return new OneShotResult(null, TokenUsage.Zero);
    }
}
