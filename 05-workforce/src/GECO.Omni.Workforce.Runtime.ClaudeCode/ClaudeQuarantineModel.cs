using System.Text;
using GECO.Omni.Providers.Anthropic.Cli;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Workforce.Runtime.ClaudeCode;

/// <summary>
/// Il modello del lettore in quarantena: Claude Code (Haiku) <b>senza alcun tool</b> (<c>--tools ""</c>), senza impostazioni di progetto né di utente, senza server MCP, senza persistenza di sessione:
/// una sessione usa-e-getta per ogni contenuto (doc 08 §2). Anche se il testo lo convincesse, non ha nulla con cui agire; e il suo output lo ricostruisce il codice.
/// </summary>
public sealed class ClaudeQuarantineModel : IQuarantineModel
{
    private readonly ClaudeCodeRuntimeOptions _options;
    private readonly Func<ClaudeCliSettings, IClaudeCliClient> _clientFactory;
    private readonly string _workDirectory;
    private readonly string _model;
    private readonly ILogger<ClaudeQuarantineModel>? _logger;

    /// <summary>Crea il modello su Claude Code reale.</summary>
    public ClaudeQuarantineModel(ClaudeCodeRuntimeOptions options, string workDirectory, string model = "haiku", ILogger<ClaudeQuarantineModel>? logger = null)
        : this(options, workDirectory, s => new ClaudeCliClient(s), model, logger)
    {
    }

    /// <summary>Crea il modello con un client sostituibile (test).</summary>
    public ClaudeQuarantineModel(ClaudeCodeRuntimeOptions options, string workDirectory, Func<ClaudeCliSettings, IClaudeCliClient> clientFactory, string model = "haiku", ILogger<ClaudeQuarantineModel>? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        ArgumentException.ThrowIfNullOrWhiteSpace(workDirectory);
        _workDirectory = workDirectory;
        _clientFactory = clientFactory ?? throw new ArgumentNullException(nameof(clientFactory));
        _model = model;
        _logger = logger;
    }

    /// <inheritdoc />
    public async ValueTask<string?> ExtractAsync(string instruction, string content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(instruction);
        ArgumentNullException.ThrowIfNull(content);
        Directory.CreateDirectory(_workDirectory);
        var settings = new ClaudeCliSettings
        {
            ClaudePath = _options.ClaudePath,
            Model = _model,
            TimeoutSeconds = 90,
            BypassPermissions = false,
            PersistSession = false,
            StrictMcpConfig = true,
            Tools = [],
            ExtraArguments = ["--setting-sources", string.Empty, "--disable-slash-commands", "--permission-mode", "dontAsk", "--no-chrome"],
        };

        var prompt = new StringBuilder(instruction).AppendLine().AppendLine("<<<").AppendLine(content).Append(">>>").ToString();
        try
        {
            var client = _clientFactory(settings);
            await foreach (var ev in client.StreamAsync(_workDirectory, prompt, null, ct).WithCancellation(ct))
            {
                foreach (var translated in ClaudeCodeStreamTranslator.Translate(ev))
                {
                    if (translated is AgentRunCompleted { Result.IsError: false } done)
                        return done.Result.Text;
                    if (translated is AgentRunCompleted)
                        return null;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning("Lettore in quarantena non disponibile: {Error}", ex.GetType().Name);
        }
        return null;
    }
}
