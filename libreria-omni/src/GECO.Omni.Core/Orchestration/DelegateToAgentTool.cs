using GECO.Omni.Abstractions;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace GECO.Omni.Core;

/// <summary>
/// Tool che consente a un agente di delegare un task a un agente subordinato in esecuzione
/// sotto un diverso <see cref="AgentProfile"/>. Abilita sistemi multi-agente gerarchici.
/// <para>
/// Quando il sub-agente si sospende (es. per approval su create_pull_request), questo tool
/// salva il resume token del figlio in <see cref="IChildSuspensionStore"/> e ritorna
/// <see cref="ToolDispatchResult.RequestsSuspension"/> = true. L'orchestratore padre
/// tratta questo come Suspend, emette RunSuspended e salva il proprio snapshot.
/// Al resume del padre, <see cref="ExecuteAsync"/> trova il token nel store e riprende il figlio.
/// </para>
/// </summary>
public sealed class DelegateToAgentTool : IAgentTool
{
    public const string Name = "delegate_to_agent";

    private readonly IAgentOrchestratorFactory _factory;
    private readonly AgentProfileRegistry _registry;
    private readonly ILogger<DelegateToAgentTool> _logger;
    private readonly IChildSuspensionStore _suspensionStore;
    private readonly int _maxDepth;
    private readonly int _currentDepth;

    /// <summary>
    /// Callback opzionale invocato in real-time per ogni evento del child agent.
    /// Parametri: (evento, nomeAgente). Usato dal Worker per pubblicare gli eventi child
    /// su Redis durante l'esecuzione, rendendoli visibili nella UI prima del completamento.
    /// </summary>
    public Action<AgentEvent, string>? ChildEventCallback { get; set; }

    public DelegateToAgentTool(
        IAgentOrchestratorFactory factory,
        AgentProfileRegistry registry,
        ILogger<DelegateToAgentTool> logger,
        IChildSuspensionStore suspensionStore,
        int maxDepth = 3,
        int currentDepth = 0)
    {
        _factory = factory;
        _registry = registry;
        _logger = logger;
        _suspensionStore = suspensionStore;
        _maxDepth = maxDepth;
        _currentDepth = currentDepth;
    }

    public string ToolName => Name;

    public AiFunctionTool GetDefinition()
    {
        var profiles = string.Join(", ", _registry.ProfileNames.Where(n => n != "default"));
        return new AiFunctionTool
        {
            Name = Name,
            Description = $"Delega un task a un sotto-agente specializzato. Profili disponibili: {profiles}. " +
                          "Usa questo tool quando il task richiede competenze specifiche di un altro profilo.",
            ParametersJson = """
            {
                "type": "object",
                "properties": {
                    "agent":   { "type": "string", "description": "Nome del profilo agente (case-insensitive)" },
                    "task":    { "type": "string", "description": "Descrizione dettagliata del task" },
                    "context": { "type": ["string", "null"], "description": "Contesto aggiuntivo opzionale" }
                },
                "required": ["agent", "task", "context"],
                "additionalProperties": false
            }
            """,
            Strict = true,
        };
    }

    public async Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default)
    {
        // ── Resume path: child agent was previously suspended ──────────────────
        var pendingSuspension = await _suspensionStore.GetAsync(toolCall.CallId);
        if (pendingSuspension is not null)
        {
            _logger.LogInformation(
                "Resuming suspended child agent '{Profile}' (token={Token})",
                pendingSuspension.ChildAgent, pendingSuspension.ChildResumeToken);

            await _suspensionStore.RemoveAsync(toolCall.CallId);
            return await RunChildAgentAsync(
                toolCall.CallId, pendingSuspension.ChildAgent,
                resumeToken: pendingSuspension.ChildResumeToken,
                freshPrompt: null,
                ct);
        }

        // ── First-time path ─────────────────────────────────────────────────────
        DelegationArgs? args;
        try
        {
            args = JsonSerializer.Deserialize<DelegationArgs>(toolCall.ArgumentsJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch
        {
            return ErrorResult(toolCall.CallId, "PARSE_ERROR", "Impossibile leggere i parametri di delegazione.");
        }

        if (args is null || string.IsNullOrWhiteSpace(args.Agent) || string.IsNullOrWhiteSpace(args.Task))
            return ErrorResult(toolCall.CallId, "MISSING_PARAMS", "Parametri 'agent' e 'task' obbligatori.");

        if (_currentDepth >= _maxDepth)
        {
            _logger.LogWarning("Delegation blocked: max nesting depth {Max} reached", _maxDepth);
            return ErrorResult(toolCall.CallId, "MAX_DEPTH",
                $"Profondità massima di delegazione raggiunta ({_maxDepth}). Rispondi direttamente.");
        }

        if (_registry.Get(args.Agent) is not { } target)
            return ErrorResult(toolCall.CallId, "UNKNOWN_PROFILE",
                $"Profilo '{args.Agent}' non trovato. Disponibili: {string.Join(", ", _registry.ProfileNames)}");

        // Attenuazione (T-03.2.2): un profilo non può delegare a un target con tool che lui
        // stesso non possiede — mai un privilege-escalation via delega a un profilo "più forte".
        // Enforcement possibile solo quando sia il chiamante (AgentToolExecutionContext, mai un
        // valore fornito dall'LLM) sia il target dichiarano i tool per nome (ToolNames): i profili
        // statici configurati via .AddTool<T>()/IncludeAll non espongono nomi risolvibili qui
        // senza risolvere i tipi via DI — restano fuori da questo controllo (confine noto, non
        // silenziato: vedi note di T-03.2.2).
        var caller = AgentToolExecutionContext.Current;
        if (caller is not null && target.ToolNames is { Length: > 0 })
        {
            var missing = target.ToolNames
                .Where(t => !caller.ToolNames.Contains(t, StringComparer.OrdinalIgnoreCase))
                .ToList();
            if (missing.Count > 0)
            {
                _logger.LogWarning(
                    "Delegation blocked: target '{Agent}' requires tools not granted to caller: {Missing}",
                    args.Agent, string.Join(", ", missing));
                return ErrorResult(toolCall.CallId, "CAPABILITY_EXCEEDED",
                    $"Delega rifiutata: il profilo '{args.Agent}' richiede tool non disponibili al chiamante: {string.Join(", ", missing)}.");
            }
        }

        _logger.LogInformation(
            "Delegating to '{Profile}' (depth {Depth}/{Max}): {Task}",
            args.Agent, _currentDepth + 1, _maxDepth, Truncate(args.Task, 200));

        var prompt = string.IsNullOrWhiteSpace(args.Context)
            ? args.Task
            : $"{args.Context}\n\n---\n\n{args.Task}";

        try
        {
            return await RunChildAgentAsync(
                toolCall.CallId, args.Agent,
                resumeToken: null,
                freshPrompt: prompt,
                ct);
        }
        catch (OperationCanceledException)
        {
            return ErrorResult(toolCall.CallId, "CANCELLED", "Delegazione annullata.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Delegation to '{Profile}' failed", args.Agent);
            return ErrorResult(toolCall.CallId, "ERROR", $"Errore durante la delegazione: {ex.Message}");
        }
    }

    // ── Core delegation helper ─────────────────────────────────────────────────

    private async Task<ToolDispatchResult> RunChildAgentAsync(
        string parentCallId,
        string agentName,
        string? resumeToken,
        string? freshPrompt,
        CancellationToken ct)
    {
        var childOrchestrator = _factory.Create(agentName);

        var stream = resumeToken is not null
            ? childOrchestrator.ResumeStreamingAsync(resumeToken, ct: ct)
            : childOrchestrator.RunStreamingAsync(freshPrompt!, ct: ct);

        string? finalText = null;
        string? childSuspendToken = null;
        AgentRunStatus status = AgentRunStatus.Completed;
        int turns = 0;
        IReadOnlyList<ToolCallLogEntry>? toolCallLog = null;

        await foreach (var ev in stream)
        {
            ChildEventCallback?.Invoke(ev, agentName);

            switch (ev)
            {
                case RunCompleted completed:
                    finalText = completed.FinalResult.FinalText;
                    status = completed.FinalResult.Status;
                    turns = completed.FinalResult.TurnCount;
                    toolCallLog = completed.FinalResult.ToolCallLog;
                    break;

                case RunError error:
                    finalText = error.Message;
                    status = error.Status;
                    break;

                case RunSuspended suspended:
                    childSuspendToken = suspended.ResumeToken;
                    _logger.LogInformation(
                        "Child agent '{Agent}' suspended; saving token={Token} for parentCallId={CallId}",
                        agentName, suspended.ResumeToken, parentCallId);
                    break;
            }
        }

        // Child suspended → propagate up to parent
        if (childSuspendToken is not null)
        {
            await _suspensionStore.StoreAsync(parentCallId, agentName, childSuspendToken);

            var suspendedJson = JsonSerializer.Serialize(new
            {
                status = "Suspended",
                reason = "child_agent_requires_approval",
                child_agent = agentName,
            });

            return new ToolDispatchResult(
                parentCallId,
                suspendedJson,
                new ToolCallLogEntry(
                    CollectionName: agentName,
                    FilterJson: "{}",
                    ValidationStatus: ToolCallValidationStatus.Allowed,
                    BlockReason: null,
                    DocumentCount: null,
                    TotalCount: null,
                    Elapsed: null,
                    ErrorMessage: null,
                    ToolName: Name),
                RequestsSuspension: true,
                // La ripresa riprende il figlio sospeso (IChildSuspensionStore): va rieseguito.
                ReexecuteOnResume: true);
        }

        _logger.LogInformation(
            "Child agent '{Profile}' completed: status={Status}, turns={Turns}",
            agentName, status, turns);

        // HOTFIX-L LAYER 1: detect coding task without git commit work
        // Only on fresh runs (not resumes) and only on successful completions
        if (freshPrompt is not null && status == AgentRunStatus.Completed && toolCallLog is not null)
        {
            var calledToolNames = toolCallLog
                .Select(e => e.ToolName ?? "")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            bool hasGitWork = calledToolNames.Contains("finish_coding_session")
                           || calledToolNames.Contains("create_pull_request");

            if (!hasGitWork && IsCodingTask(freshPrompt))
            {
                _logger.LogWarning(
                    "HOTFIX-L: child '{Agent}' completed coding task without finish_coding_session/create_pull_request. Tools used: {Tools}",
                    agentName, string.Join(", ", calledToolNames.Order()));

                return new ToolDispatchResult(
                    parentCallId,
                    JsonSerializer.Serialize(new
                    {
                        status = "Failed",
                        code = "CHILD_AGENT_NO_GIT_WORK",
                        message = "Il Developer Agent ha risposto con testo ma non ha eseguito commit né aperto una PR. " +
                                  $"Tool usati: {string.Join(", ", calledToolNames.Order())}. " +
                                  "Il Developer Agent deve usare start_coding_session → code_editor → finish_coding_session → create_pull_request. " +
                                  "Ritenta la delega specificando che le modifiche DEVONO essere committate e pushate.",
                        child_response_preview = Truncate(finalText ?? "", 200),
                    }),
                    new ToolCallLogEntry(agentName, "{}", ToolCallValidationStatus.Blocked,
                        "CHILD_AGENT_NO_GIT_WORK", null, null, null, "CHILD_AGENT_NO_GIT_WORK",
                        ToolName: Name));
            }
        }

        var output = JsonSerializer.Serialize(new
        {
            agent = agentName,
            status = status.ToString(),
            turns,
            response = finalText,
        });

        return new ToolDispatchResult(parentCallId, output,
            new ToolCallLogEntry(
                CollectionName: agentName,
                FilterJson: "{}",
                ValidationStatus: ToolCallValidationStatus.Allowed,
                BlockReason: null,
                DocumentCount: null,
                TotalCount: null,
                Elapsed: null,
                ErrorMessage: status == AgentRunStatus.Error ? finalText : null,
                ToolName: Name));
    }

    public bool IsEnabled() => _registry.HasProfiles;

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static ToolDispatchResult ErrorResult(string callId, string code, string message) =>
        new(callId,
            $"{{\"error\":\"{code}\",\"message\":\"{message}\"}}",
            new ToolCallLogEntry(
                CollectionName: Name,
                FilterJson: "",
                ValidationStatus: ToolCallValidationStatus.Blocked,
                BlockReason: message,
                DocumentCount: null,
                TotalCount: null,
                Elapsed: null,
                ErrorMessage: message,
                ToolName: Name));

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";

    // Keywords that indicate the task involves modifying files in a repository
    private static readonly string[] CodingTaskKeywords =
    [
        "file", "codice", "code", "implementa", "implement", "aggiungi", "add",
        "modifica", "modify", "edit", "scrivi", "write", "crea", "create",
        "readme", "commit", "branch", "feature", "bugfix", "hotfix", "refactor",
        "fix", "bug", "sviluppa", "develop", "repository", "repo", "git",
        ".cs", ".ts", ".js", ".py", ".java", ".go", ".rs", ".html", ".css",
    ];

    private static bool IsCodingTask(string prompt)
    {
        var lower = prompt.ToLowerInvariant();
        return CodingTaskKeywords.Any(k => lower.Contains(k));
    }

    private sealed class DelegationArgs
    {
        public string Agent { get; set; } = null!;
        public string Task { get; set; } = null!;
        public string? Context { get; set; }
    }
}
