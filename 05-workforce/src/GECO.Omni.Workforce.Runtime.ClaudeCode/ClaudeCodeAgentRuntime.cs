using System.Runtime.CompilerServices;
using GECO.Omni.Providers.Anthropic.Cli;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Workforce.Runtime.ClaudeCode;

/// <summary>
/// <see cref="IAgentRuntime"/> su Claude Code: un turno è un processo <c>claude -p --output-format stream-json</c> avviato da
/// <see cref="IClaudeCliClient"/> (pacchetto <c>GECO.Omni.Providers.Anthropic.Cli</c>) con l'avvio isolato di
/// <see cref="ClaudeCodeLaunch"/>.
/// </summary>
/// <remarks>
/// Un client nuovo per ogni turno: il client tiene in memoria «l'ultima sessione per cartella» e la riprenderebbe da sé;
/// qui la sessione la sceglie il Runner (<see cref="AgentRunRequest.SessionId"/>), quindi la memoria del client deve partire
/// vuota a ogni turno.
/// </remarks>
public sealed class ClaudeCodeAgentRuntime : IAgentRuntime
{
    private readonly Func<ClaudeCliSettings, IClaudeCliClient> _clientFactory;
    private readonly ClaudeCodeRuntimeOptions _options;
    private readonly ILogger<ClaudeCodeAgentRuntime>? _logger;

    /// <summary>Crea il runtime con il client CLI di Omni.</summary>
    public ClaudeCodeAgentRuntime(ClaudeCodeRuntimeOptions options, ILogger<ClaudeCodeAgentRuntime>? logger = null)
        : this(settings => new ClaudeCliClient(settings), options, logger)
    {
    }

    /// <summary>Crea il runtime con una fabbrica di client (nei test, un client finto).</summary>
    public ClaudeCodeAgentRuntime(Func<ClaudeCliSettings, IClaudeCliClient> clientFactory, ClaudeCodeRuntimeOptions options, ILogger<ClaudeCodeAgentRuntime>? logger = null)
    {
        _clientFactory = clientFactory ?? throw new ArgumentNullException(nameof(clientFactory));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<AgentRunEvent> RunAsync(AgentRunRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ClaudeCliSettings? settings = null;
        string? launchError = null;
        try
        {
            settings = ClaudeCodeLaunch.Settings(request, _options);
        }
        catch (Exception ex) when (ex is ArgumentException or FileNotFoundException)
        {
            // Una configurazione sbagliata non avvia nulla: è l'esito del turno, non un'eccezione per chi itera.
            _logger?.LogError(ex, "Turno di {Agent} non avviato", request.Identity.AgentId);
            launchError = ex.Message;
        }

        if (settings is null)
        {
            yield return new AgentRunCompleted(new AgentRunResult { IsError = true, ErrorDetail = launchError });
            yield break;
        }

        var client = _clientFactory(settings);
        var completed = false;
        await foreach (var ev in client.StreamAsync(request.WorkingDirectory, request.Prompt, null, ct).WithCancellation(ct))
        {
            foreach (var translated in ClaudeCodeStreamTranslator.Translate(ev))
            {
                if (translated is AgentRunCompleted)
                {
                    if (completed)
                        continue; // il client garantisce un solo result; per sicurezza se ne tiene il primo
                    completed = true;
                }

                yield return translated;
            }
        }

        if (!completed)
            yield return new AgentRunCompleted(new AgentRunResult { IsError = true, ErrorDetail = "Il CLI ha chiuso lo stream senza un risultato." });
    }
}
