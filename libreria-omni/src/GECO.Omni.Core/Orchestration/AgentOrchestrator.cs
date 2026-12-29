using GECO.Omni.Abstractions;
using Microsoft.Extensions.Logging;
using System.Runtime.CompilerServices;
using System.Text;

namespace GECO.Omni.Core;

/// <summary>
/// Motore del ciclo agentico: invia il prompt al modello, esegue le tool call in parallelo
/// con gate di approvazione e tracciatura OpenTelemetry, alimenta i risultati e ritorna
/// quando il modello produce una risposta testuale finale o si raggiunge il limite di turni.
/// <para>
/// Supporta la Durable Execution (Fase 7): quando la strategia di approvazione restituisce
/// <see cref="ToolApprovalDecision.Suspend"/>, il run viene sospeso, lo stato viene
/// serializzato tramite <see cref="IOrchestratorStateStore"/> e il metodo termina
/// emettendo <see cref="RunSuspended"/>. Il run può essere ripreso chiamando
/// <see cref="ResumeStreamingAsync"/>.
/// </para>
/// </summary>
public sealed class AgentOrchestrator
{
    private readonly TimeProvider _time;

    public const string DefaultProviderKey = "openai";

    private readonly IAiResponsesClient _client;
    private readonly IReadOnlyList<IAgentTool> _tools;
    private readonly IReadOnlyDictionary<string, IAgentTool> _toolMap;
    private readonly IEnumerable<IAgentCapabilityContributor> _contributors;
    private readonly GecoOmniSettings _settings;
    private readonly AgentProfile? _profile;
    private readonly IAgenticContextProvider? _contextProvider;
    private readonly IVectorStoreContextAccessor? _vsContextAccessor;
    private readonly AgentExecutionControl? _executionControl;
    private readonly IToolExecutionStrategy _executionStrategy;
    private readonly IOrchestratorStateStore? _orchestratorStateStore;
    private readonly IRunHistoryReader? _runHistoryReader;
    private readonly ILogger<AgentOrchestrator> _logger;
    private readonly IReadOnlyList<IAgentMiddleware> _middlewares;
    private readonly ICapabilityTokenService? _tokenService;

    /// <summary>Costruttore da profilo — usato da <see cref="IAgentOrchestratorFactory"/>.</summary>
    public AgentOrchestrator(
        IAiResponsesClientResolver resolver,
        AgentProfile profile,
        GecoOmniSettings settings,
        IToolExecutionStrategy executionStrategy,
        ILogger<AgentOrchestrator> logger,
        IAgenticContextProvider? contextProvider = null,
        IVectorStoreContextAccessor? vsContextAccessor = null,
        AgentExecutionControl? executionControl = null,
        IOrchestratorStateStore? orchestratorStateStore = null,
        IRunHistoryReader? runHistoryReader = null,
        IEnumerable<IAgentMiddleware>? middlewares = null,
        ICapabilityTokenService? tokenService = null, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _client = resolver.GetClient(profile.Provider ?? DefaultProviderKey);
        _profile = profile;
        _tools = profile.Tools;
        _toolMap = profile.ToolMap;
        _contributors = profile.Contributors;
        _settings = settings;
        _executionStrategy = executionStrategy;
        _logger = logger;
        _contextProvider = contextProvider;
        _vsContextAccessor = vsContextAccessor;
        _executionControl = executionControl;
        _orchestratorStateStore = orchestratorStateStore;
        _runHistoryReader = runHistoryReader;
        _middlewares = middlewares?.ToList() ?? [];
        _tokenService = tokenService;
    }

    /// <summary>Costruttore DI — backward compatible, usa tutti i tool registrati.</summary>
    public AgentOrchestrator(
        IAiResponsesClientResolver resolver,
        AgentToolDispatcher dispatcher,
        IEnumerable<IAgentCapabilityContributor> contributors,
        GecoOmniSettings settings,
        IToolExecutionStrategy executionStrategy,
        ILogger<AgentOrchestrator> logger,
        IAgenticContextProvider? contextProvider = null,
        IVectorStoreContextAccessor? vsContextAccessor = null,
        AgentExecutionControl? executionControl = null,
        IOrchestratorStateStore? orchestratorStateStore = null,
        IRunHistoryReader? runHistoryReader = null,
        IEnumerable<IAgentMiddleware>? middlewares = null,
        ICapabilityTokenService? tokenService = null, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _client = resolver.GetClient(DefaultProviderKey);
        _tools = dispatcher.GetAllTools();
        _toolMap = _tools.ToDictionary(t => t.ToolName, StringComparer.OrdinalIgnoreCase);
        _contributors = contributors;
        _settings = settings;
        _executionStrategy = executionStrategy;
        _logger = logger;
        _contextProvider = contextProvider;
        _vsContextAccessor = vsContextAccessor;
        _executionControl = executionControl;
        _orchestratorStateStore = orchestratorStateStore;
        _runHistoryReader = runHistoryReader;
        _middlewares = middlewares?.ToList() ?? [];
        _tokenService = tokenService;
    }

    /// <summary>
    /// Sets the child-event callback on any <see cref="DelegateToAgentTool"/> present in
    /// this orchestrator's tool set so the caller can observe child agent events in real-time.
    /// Must be called before <see cref="RunStreamingAsync"/> / <see cref="ResumeStreamingAsync"/>.
    /// </summary>
    public void ConfigureChildEventCallback(Action<AgentEvent, string>? callback)
    {
        foreach (var tool in _tools.OfType<DelegateToAgentTool>())
            tool.ChildEventCallback = callback;
    }

    private int EffectiveMaxTurns => _profile?.MaxTurns ?? 5;

    private string EffectiveModel(string? callOverride) =>
        callOverride ?? _contextProvider?.GetDefaultModel() ?? _profile?.Model ?? _settings.Model;

    private async Task<string> BuildSystemPromptAsync(string userPrompt = "", CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Sei un assistente AI integrato nella piattaforma GECO Omni.");
        sb.AppendLine("Rispondi sempre in italiano, in modo conciso e diretto.");
        sb.AppendLine($"La data e ora corrente è: {_time.GetUtcNow().UtcDateTime:yyyy-MM-ddTHH:mm:ssZ} (UTC).");

        var enabled = _contributors.Where(c => c.IsEnabled).ToList();
        int toolCount = enabled.Sum(c => c.ToolCount);

        if (toolCount > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"HAI {toolCount} TOOL DISTINTI — scegli quello corretto in base all'intento dell'utente:");
            int n = 1;
            foreach (var contributor in enabled)
                contributor.BuildToolListSection(sb, ref n);
        }

        foreach (var contributor in enabled)
            contributor.BuildContextSection(sb);

        if (!string.IsNullOrWhiteSpace(_profile?.ToolUsagePolicy))
        {
            sb.AppendLine();
            sb.AppendLine("# Strategia uso tool");
            sb.AppendLine(_profile!.ToolUsagePolicy);
        }

        var extra = _profile?.SystemInstructions;
        if (extra is { Length: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("ISTRUZIONI AGGIUNTIVE:");
            sb.AppendLine(extra);
        }

        if (_contextProvider is not null)
        {
            var userCtx = await _contextProvider.GetUserContextAsync();
            if (userCtx is not null)
            {
                sb.AppendLine();
                sb.AppendLine("UTENTE CORRENTE:");
                if (userCtx.DisplayName is not null) sb.AppendLine($"Nome: {userCtx.DisplayName}");
                if (userCtx.Email is not null) sb.AppendLine($"Email: {userCtx.Email}");
                if (userCtx.Role is not null) sb.AppendLine($"Ruolo: {userCtx.Role}");
                if (userCtx.TenantName is not null) sb.AppendLine($"Azienda: {userCtx.TenantName}");
                foreach (var claim in userCtx.CustomClaims)
                    sb.AppendLine($"{claim.Key}: {claim.Value}");
                sb.AppendLine("Saluta l'utente per nome quando apre la chat o chiede chi è.");
            }
        }

        var prompt = sb.ToString();

        foreach (var middleware in _middlewares)
            prompt = await middleware.EnrichSystemPromptAsync(userPrompt, prompt, _contextProvider, ct);

        _logger.LogInformation(
            "System prompt built: {Length} chars, {ToolCount} tools enabled",
            prompt.Length, toolCount);
        _logger.LogDebug("System prompt:\n{SystemPrompt}", prompt);

        return prompt;
    }

    // ─── Public API ─────────────────────────────────────────────────────────

    /// <summary>
    /// Esegue il ciclo agentico e restituisce il risultato finale.
    /// Wrapper sincrono su <see cref="RunStreamingAsync"/>.
    /// </summary>
    public async Task<AgentRunResult> RunAsync(
        string userPrompt,
        IReadOnlyList<VectorStoreDescriptor>? vectorStores = null,
        string? modelOverride = null,
        string? previousResponseId = null,
        CancellationToken ct = default)
    {
        AgentRunResult? result = null;
        await foreach (var evt in RunStreamingAsync(userPrompt, vectorStores, modelOverride, previousResponseId, ct))
        {
            if (evt is RunCompleted completed)
                result = completed.FinalResult;
            else if (evt is RunError error)
                result = new AgentRunResult(error.Message, [], 0, null, error.Status, [], EffectiveModel(modelOverride), error.LastResponseId);
        }
        return result ?? new AgentRunResult("Nessuna risposta.", [], 0, null, AgentRunStatus.Error, [], EffectiveModel(modelOverride));
    }

    /// <summary>
    /// Esegue il ciclo agentico emettendo eventi man mano che avvengono.
    /// Apre un'<c>Activity</c> "AgentRun" per la tracciatura distribuita.
    /// Può emettere <see cref="RunSuspended"/> se un tool richiede approvazione asincrona.
    /// </summary>
    public async IAsyncEnumerable<AgentEvent> RunStreamingAsync(
        string userPrompt,
        IReadOnlyList<VectorStoreDescriptor>? vectorStores = null,
        string? modelOverride = null,
        string? previousResponseId = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var runActivity = OmniActivitySource.Source.StartActivity("AgentRun");
        runActivity?.SetTag("agent.profile", _profile?.Name ?? "default");
        runActivity?.SetTag("agent.model", EffectiveModel(modelOverride));

        _vsContextAccessor?.Set(vectorStores ?? []);

        var log = new List<ToolCallLogEntry>();
        var turnUsages = new List<TurnUsageSnapshot>();
        int turn = 0;
        var maxTurns = EffectiveMaxTurns;

        var runId = Guid.NewGuid().ToString("N")[..16];
        using var _ = _logger.BeginScope(new Dictionary<string, object?>
        {
            ["AgentRunId"] = runId,
            ["AgentProfile"] = _profile?.Name ?? "default",
            ["VectorStores"] = vectorStores is { Count: > 0 }
                ? string.Join(",", vectorStores.Select(v => v.Name))
                : "(none)",
        });

        if (vectorStores is { Count: > 0 })
            _logger.LogInformation(
                "Agent — VS descriptor attivi: {Count} store: {Names}",
                vectorStores.Count, string.Join(",", vectorStores.Select(v => v.Name)));

        var tools = _tools.Where(t => t.IsEnabled())
            .Select(t => (AiTool)t.GetDefinition())
            .ToList();

        var agentOptions = new AiRequestOptions
        {
            Model = EffectiveModel(modelOverride),
            Messages = previousResponseId is null
                ? [AiMessage.Developer(await BuildSystemPromptAsync(userPrompt, ct)), AiMessage.User(userPrompt)]
                : [AiMessage.User(userPrompt)],
            Tools = tools,
            ToolChoice = _profile?.ToolChoice ?? AiToolChoice.Auto,
            Temperature = 0f,
            StoreOutput = true,
            TruncationMode = AiTruncationMode.Auto,
            PreviousResponseId = previousResponseId,
        };

        turn++;
        yield return new TurnStarted(turn, maxTurns);
        _logger.LogInformation(
            "Agent run start — model={Model}, tools=[{Tools}], userMessage={UserMessage}",
            agentOptions.Model,
            string.Join(", ", _tools.Where(t => t.IsEnabled()).Select(t => t.ToolName)),
            TruncateStr(userPrompt, 300));
        _logger.LogDebug("Agent turn {Turn}/{Max} — initial prompt", turn, maxTurns);

        AiResponse response;
        RunError? initError = null;
        try
        {
            response = await _client.CreateResponseAsync(agentOptions, ct);
        }
        catch (OperationCanceledException)
        {
            initError = new RunError("La richiesta è stata annullata.", AgentRunStatus.Cancelled, previousResponseId);
            response = default!;
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("API key"))
        {
            _logger.LogError(ex, "API key not configured for tenant");
            initError = new RunError("API key non configurata. Contatta l'amministratore.", AgentRunStatus.Error, previousResponseId);
            response = default!;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "API error on initial call");
            initError = new RunError("Errore nella comunicazione con il servizio AI. Riprova.", AgentRunStatus.Error, previousResponseId);
            response = default!;
        }

        if (initError is not null)
        {
            yield return initError;
            yield break;
        }

        await foreach (var evt in RunLoopAsync(response, agentOptions, turn, maxTurns, log, turnUsages, null, modelOverride, ct))
            yield return evt;
    }

    /// <summary>
    /// Riprende un run precedentemente sospeso tramite un <paramref name="resumeToken"/>.
    /// Carica lo snapshot dallo store, esegue i tool call pendenti (il resume implica approvazione)
    /// e continua il ciclo agentico da dove era stato interrotto.
    /// <para>
    /// RT-4 — Fallback automatico a text-prepend reconstruction in due scenari:
    /// <list type="bullet">
    ///   <item>Scenario A: snapshot presente ma <c>SubmitFunctionCallOutputsAsync</c> restituisce
    ///     HTTP 400 (sessione OpenAI scaduta) → ricostruzione da snapshot.</item>
    ///   <item>Scenario B: snapshot assente (Worker riavviato) e <paramref name="traceId"/> fornito
    ///     con <see cref="IRunHistoryReader"/> disponibile → ricostruzione da eventi.</item>
    /// </list>
    /// </para>
    /// </summary>
    public async IAsyncEnumerable<AgentEvent> ResumeStreamingAsync(
        string resumeToken,
        string? traceId = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (_orchestratorStateStore is null)
        {
            yield return new RunError(
                "IOrchestratorStateStore non configurato: impossibile riprendere un run sospeso.",
                AgentRunStatus.Error);
            yield break;
        }

        var snapshot = await _orchestratorStateStore.GetOrchestratorStateAsync(resumeToken, ct);

        // ── Scenario B: snapshot assente (Worker restart) ─────────────────────
        if (snapshot is null)
        {
            if (_runHistoryReader is not null && traceId is not null)
            {
                _logger.LogWarning(
                    "RT-4 Scenario B: snapshot not found for token {Token} — " +
                    "attempting event-based reconstruction from traceId {TraceId}",
                    resumeToken, traceId);

                IReadOnlyList<RunHistoryEntry> entries = [];
                RunError? historyReadError = null;
                try { entries = await _runHistoryReader.GetHistoryAsync(traceId, ct); }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "RT-4: failed to read history for traceId {TraceId}", traceId);
                    historyReadError = new RunError(
                        "Snapshot non disponibile e lettura cronologia eventi fallita. Impossibile riprendere il run.",
                        AgentRunStatus.Error);
                }

                if (historyReadError is not null)
                {
                    yield return historyReadError;
                    yield break;
                }

                var reconstructedPrompt = BuildPromptFromEvents(entries);
                _logger.LogInformation(
                    "RT-4 Scenario B: starting fallback run from {Count} history entries (traceId={TraceId})",
                    entries.Count, traceId);

                await foreach (var evt in RunStreamingAsync(reconstructedPrompt, ct: ct))
                    yield return evt;
                yield break;
            }

            yield return new RunError(
                $"Snapshot non trovato per il token '{resumeToken}'. " +
                "Il Worker potrebbe essere stato riavviato. Ripetere l'operazione.",
                AgentRunStatus.Error);
            yield break;
        }

        _logger.LogInformation("Agent resume from token {Token}, turn {Turn}/{Max}",
            resumeToken, snapshot.TurnNumber, snapshot.MaxTurns);

        var log = new List<ToolCallLogEntry>(snapshot.ToolCallLog);
        var turnUsages = new List<TurnUsageSnapshot>(snapshot.TurnUsages);
        var turn = snapshot.TurnNumber;
        var maxTurns = snapshot.MaxTurns;
        var modelOverride = snapshot.ModelOverride;

        var tools = _tools.Where(t => t.IsEnabled())
            .Select(t => (AiTool)t.GetDefinition())
            .ToList();

        var agentOptions = new AiRequestOptions
        {
            Model = EffectiveModel(modelOverride),
            Messages = [.. snapshot.Messages],
            Tools = tools,
            ToolChoice = _profile?.ToolChoice ?? AiToolChoice.Auto,
            Temperature = 0f,
            StoreOutput = true,
            TruncationMode = AiTruncationMode.Auto,
        };

        // F0.7 (D12): le chiamate gia' eseguite fino in fondo prima della sospensione si riusano — il
        // tool non viene rieseguito e i suoi eventi non si riemettono (il consumatore li ha gia' visti
        // e loggati alla prima esecuzione). Prima di F0.7 la ripresa rieseguiva TUTTE le chiamate del
        // turno: una seconda tornata di chiamate al modello che sovrascriveva la prima.
        var giaEseguite = new Dictionary<string, ToolDispatchResult>(StringComparer.Ordinal);
        if (snapshot.CompletedToolCalls is { Count: > 0 } completate)
            foreach (var r in completate)
                giaEseguite.TryAdd(r.CallId, r);

        var daEseguire = snapshot.PendingToolCalls.Where(tc => !giaEseguite.ContainsKey(tc.CallId)).ToList();
        _logger.LogInformation(
            "Agent resume: {Reused} chiamata/e gia' eseguita/e riusata/e, {Executed} da eseguire",
            snapshot.PendingToolCalls.Count - daEseguire.Count, daEseguire.Count);

        // Emit dispatch events for the calls that are executed now
        foreach (var tc in daEseguire)
            yield return new ToolCallDispatched(tc.FunctionName, tc.ArgumentsJson);

        // Execute the remaining calls directly — resume itself represents human approval. Taint (T-08.2.1)
        // riflette tutto ciò che è già stato letto prima della sospensione.
        var taintedOnResume = snapshot.ToolCallLog.Any(e => e.ProducedUntrustedContent);
        var eseguiteOra = await Task.WhenAll(
            daEseguire.Select(tc => ExecuteApprovedToolAsync(tc, taintedOnResume, ct)));

        for (var i = 0; i < eseguiteOra.Length; i++)
        {
            var d = eseguiteOra[i];
            log.Add(d.LogEntry with { TurnNumber = turn });
            // Tappa 1.2b: `ToolName` è string non-nullable (default
            // ""), quindi `?? d.CallId` non scattava mai su un tool che dimentica di valorizzarlo in un
            // ErrorResult — l'evento arrivava con nome vuoto, invisibile a chi fa switch su ToolName
            // (es. LiveTranslatorGenerico). `eseguiteOra` è allineato per indice a `daEseguire`
            // (stesso Select che li ha generati), quindi FunctionName è sempre risolvibile da lì.
            var nome = d.LogEntry.ToolName is { Length: > 0 } t ? t : daEseguire[i].FunctionName;
            yield return new ToolCallCompleted(nome, d);
        }

        // Al modello vanno i risultati di TUTTE le chiamate del turno, nell'ordine originale:
        // riusati per quelle gia' eseguite, appena ottenuti per le altre.
        var dispatched = new ToolDispatchResult[snapshot.PendingToolCalls.Count];
        var prossimaEseguita = 0;
        for (var i = 0; i < dispatched.Length; i++)
            dispatched[i] = giaEseguite.TryGetValue(snapshot.PendingToolCalls[i].CallId, out var riusata)
                ? riusata
                : eseguiteOra[prossimaEseguita++];

        turn++;
        yield return new TurnStarted(turn, maxTurns);
        _logger.LogDebug("Agent resume turn {Turn}/{Max} — submitting tool outputs", turn, maxTurns);

        var outputs = dispatched.Select(d => AiFunctionCallOutput.From(d.CallId, d.OutputJson));

        AiResponse response;
        RunError? resumeError = null;
        bool fallback400 = false;

        try
        {
            response = await _client.SubmitFunctionCallOutputsAsync(
                snapshot.LastResponseId!, outputs, agentOptions, ct);
        }
        catch (AiHttpException ex) when (ex.Status == 400)
        {
            // ── Scenario A: sessione OpenAI scaduta ───────────────────────────
            _logger.LogWarning(
                "RT-4 Scenario A: native resume failed (HTTP 400) on turn {Turn} — " +
                "falling back to text-prepend reconstruction (token={Token})",
                turn, resumeToken);
            fallback400 = true;
            response = default!;
        }
        catch (OperationCanceledException)
        {
            resumeError = new RunError("La richiesta è stata annullata.", AgentRunStatus.Cancelled);
            response = default!;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "API error on resume turn {Turn}", turn);
            resumeError = new RunError("Errore nella comunicazione con il servizio AI durante la ripresa.", AgentRunStatus.Error);
            response = default!;
        }

        // ── Scenario A fallback: ricostruzione da snapshot ────────────────────
        if (fallback400)
        {
            var reconstructedPrompt = BuildPromptFromSnapshot(snapshot, dispatched);
            _logger.LogInformation(
                "RT-4 Scenario A: starting fallback run from snapshot " +
                "(toolLog={LogCount}, justApproved={ApprovedCount})",
                snapshot.ToolCallLog.Count, dispatched.Length);
            await foreach (var evt in RunStreamingAsync(reconstructedPrompt, ct: ct))
                yield return evt;
            yield break;
        }

        if (resumeError is not null)
        {
            yield return resumeError;
            yield break;
        }

        await foreach (var evt in RunLoopAsync(response, agentOptions, turn, maxTurns, log, turnUsages, snapshot.AccumulatedUsage, modelOverride, ct))
            yield return evt;
    }

    // ─── Core loop (shared by RunStreamingAsync and ResumeStreamingAsync) ───

    private async IAsyncEnumerable<AgentEvent> RunLoopAsync(
        AiResponse firstResponse,
        AiRequestOptions agentOptions,
        int turn,
        int maxTurns,
        List<ToolCallLogEntry> log,
        List<TurnUsageSnapshot> turnUsages,
        AiUsage? initialUsage,
        string? modelOverride,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var response = firstResponse;
        var usage = initialUsage;
        string? lastResponseId = response.Id;

        while (true)
        {
            usage = Accumulate(usage, response.Usage);
            if (response.Usage is not null)
                turnUsages.Add(new TurnUsageSnapshot(turn, response.Usage.InputTokens, response.Usage.OutputTokens));

            if (response.ToolCalls.Count == 0)
            {
                var text = response.Text ?? string.Empty;
                if (string.IsNullOrWhiteSpace(text))
                {
                    _logger.LogWarning("Model produced empty text with no tool calls on turn {Turn}", turn);
                    yield return new RunError("Il modello non ha prodotto una risposta.", AgentRunStatus.Error, lastResponseId);
                    yield break;
                }
                _logger.LogInformation("Model response: {Text}", TruncateStr(text, 500));
                _logger.LogInformation(
                    "Agent run completed: turns={TurnCount}, toolCalls={ToolCallCount}, in={InputTokens}, out={OutputTokens}",
                    turn, log.Count, usage?.InputTokens ?? 0, usage?.OutputTokens ?? 0);
                yield return new RunCompleted(
                    new AgentRunResult(text, log.AsReadOnly(), turn, usage, AgentRunStatus.Completed,
                        turnUsages.AsReadOnly(), EffectiveModel(modelOverride), lastResponseId));
                yield break;
            }

            if (turn >= maxTurns)
            {
                _logger.LogWarning("Agent hit max turns ({Max})", maxTurns);
                yield return new RunCompleted(
                    new AgentRunResult(
                        "Ho raggiunto il numero massimo di passaggi senza produrre una risposta definitiva.",
                        log.AsReadOnly(), turn, usage, AgentRunStatus.MaxTurnsReached,
                        turnUsages.AsReadOnly(), EffectiveModel(modelOverride), lastResponseId));
                yield break;
            }

            if (_executionControl is not null)
            {
                await _executionControl.WaitIfPausedAsync(ct);
                var injected = _executionControl.DrainInjectedMessages();
                if (injected.Count > 0)
                    foreach (var msg in injected)
                        agentOptions.Messages!.Add(AiMessage.User(msg));
            }

            // ── Low-turns warning injection ───────────────────────────────────
            var remaining = maxTurns - turn;
            if (_profile?.LowTurnsWarning is { Length: > 0 } warning
                && remaining == _profile.LowTurnsThreshold)
            {
                var warningText = warning.Replace("{remaining}", remaining.ToString())
                                         .Replace("{maxTurns}", maxTurns.ToString());
                agentOptions.Messages!.Add(AiMessage.Developer(warningText));
                _logger.LogInformation(
                    "Low-turns warning injected at turn {Turn}/{Max} (remaining={Remaining})",
                    turn, maxTurns, remaining);
            }

            _logger.LogDebug("Turn {Turn}: dispatching {N} tool call(s)", turn, response.ToolCalls.Count);

            // After the first batch of tool calls, relax Required → Auto so the model
            // can produce a text response once it has completed all mandatory tool steps.
            if (agentOptions.ToolChoice?.Kind == AiToolChoiceKind.Required && log.Count == 0)
                agentOptions.ToolChoice = AiToolChoice.Auto;

            // Tool-firewall (T-08.2.1): provenienza "contenuto" per questo turno se un turno
            // PRECEDENTE ha già restituito contenuto non fidato al modello — calcolato una sola
            // volta per turno, prima del dispatch, così le chiamate dello stesso turno (decise dal
            // modello tutte insieme, prima di vedersi reciprocamente i risultati) condividono lo
            // stesso giudizio di provenienza.
            var tainted = log.Any(e => e.ProducedUntrustedContent);

            foreach (var tc in response.ToolCalls)
            {
                _logger.LogInformation(
                    "Tool call → {ToolName}  args={Args}",
                    tc.FunctionName, TruncateStr(tc.ArgumentsJson, 500));
                yield return new ToolCallDispatched(tc.FunctionName, tc.ArgumentsJson);
            }

            // ── Batch dispatch with suspend detection ────────────────────────
            AiToolCall? suspendedCall = null;
            var dispatchResults = new ToolDispatchResult?[response.ToolCalls.Count];
            // F0.7 (D12): quali chiamate del batch sono state eseguite fino in fondo con un risultato
            // definitivo. Se il batch sospende, queste NON vanno rieseguite alla ripresa.
            var risultatoDefinitivo = new bool[response.ToolCalls.Count];

            // Correzione (31 agosto 2026, ORDINE-LAVORO-PRODOTTO-CQS.md, "la race del dispatch
            // parallelo"): un tool che decide Suspend NON cancella più i fratelli di batch ancora in
            // volo. La sospensione impedisce nuovi dispatch (il controllo `if (suspendedCall is not
            // null)` sotto, dopo `Task.WhenAll`, ferma il loop prima del turno successivo — invariato),
            // non uccide lavoro già in corso: i fratelli sono già dispacciati, una chiamata LLM (es. il
            // giudice di coerenza) è già partita e già pagata. Troncarla non risparmiava nulla —
            // buttava via la risposta e produceva "controllo non concluso" al posto dell'esito vero,
            // sempre nella direzione peggiore (mai un falso verde). "Esito uno, cause tutte"
            // (LiveTranslatorGenerico.DerivaEsitoBase, Punto 3) funziona solo se ogni nodo del batch ha
            // la possibilità di rispondere — un nodo ucciso prima di rispondere non ha nulla da
            // aggregare. Misurato dal vivo: 3 blocchi falsi su 16 run del gate, sempre lo stesso
            // pattern (il giudice, unica chiamata LLM del batch, strutturalmente il più lento, troncato
            // da un fratello deterministico più veloce). Prima di questa correzione un
            // `CancellationTokenSource` locale (`dispatchCts`) veniva cancellato dal primo tool che
            // decideva Suspend; ora ogni tool riceve direttamente `ct` (la cancellazione esterna del
            // run, mai una cancellazione interna fra fratelli) e nessuno tronca nessun altro.
            var dispatchTasks = response.ToolCalls.Select((tc, i) => Task.Run(async () =>
            {
                var (decision, result) = await DispatchWithDecisionAsync(tc, tainted, ct);
                dispatchResults[i] = result;

                // Risultato definitivo, da NON rieseguire alla ripresa:
                //  - Approved: eseguita fino in fondo (F0.7);
                //  - Denied (negata dalla strategia, tool sconosciuto, token non valido): il risultato e' la
                //    negazione. Una chiamata negata non si esegue MAI, nemmeno alla ripresa: la ripresa approva
                //    la chiamata sospesa, non le sorelle negate (F0.9, D15);
                //  - Suspend DOPO l'esecuzione (RequestsSuspension) con risultato completo (F0.7).
                // Non sono definitivi: una sospensione PRIMA dell'esecuzione (SuspendedResult, senza
                // RequestsSuspension: l'approvazione umana la fa eseguire alla ripresa) e un risultato che chiede
                // la riesecuzione (AskUserQuestionTool, DelegateToAgentTool: e' la ripresa a chiuderli).
                risultatoDefinitivo[i] = decision != ToolApprovalDecision.Suspend
                    || (result.RequestsSuspension && !result.ReexecuteOnResume);

                if (decision == ToolApprovalDecision.Suspend)
                    Interlocked.CompareExchange(ref suspendedCall, tc, null);
            })).ToList();

            await Task.WhenAll(dispatchTasks);

            var dispatched = dispatchResults.Where(d => d is not null).Select(d => d!).ToArray();

            foreach (var d in dispatched)
            {
                log.Add(d.LogEntry with { TurnNumber = turn });
                // Tappa 1.2b: `ToolName` è string non-nullable
                // (default ""), quindi `?? d.CallId` non scattava mai su un tool che dimentica di
                // valorizzarlo in un ErrorResult. Qui `dispatched` ha già perso l'allineamento per
                // indice con `response.ToolCalls` (il filtro `Where(d is not null)` sopra), quindi il
                // match va per CallId, non per posizione.
                var nome = d.LogEntry.ToolName is { Length: > 0 } t
                    ? t
                    : response.ToolCalls.FirstOrDefault(tc => tc.CallId == d.CallId)?.FunctionName ?? d.CallId;
                yield return new ToolCallCompleted(nome, d);
            }

            // ── Handle suspend ────────────────────────────────────────────────
            if (suspendedCall is not null)
            {
                var resumeToken = Guid.NewGuid().ToString("N");
                var snapshot = new AgentStateSnapshot(
                    TurnNumber: turn,
                    MaxTurns: maxTurns,
                    PendingToolCalls: response.ToolCalls,
                    Messages: agentOptions.Messages!.AsReadOnly(),
                    ToolCallLog: log.AsReadOnly(),
                    TurnUsages: turnUsages.AsReadOnly(),
                    AccumulatedUsage: usage,
                    ModelOverride: modelOverride,
                    LastResponseId: response.Id,
                    CompletedToolCalls: dispatchResults
                        .Where((r, i) => r is not null && risultatoDefinitivo[i])
                        .Select(r => r!)
                        .ToList());

                if (_orchestratorStateStore is not null)
                    await _orchestratorStateStore.SaveOrchestratorStateAsync(resumeToken, snapshot, ct);
                else
                    _logger.LogWarning(
                        "IOrchestratorStateStore non configurato: lo stato del run sospeso non verrà persistito (resumeToken={Token})",
                        resumeToken);

                _logger.LogInformation("Agent run suspended, resumeToken={Token}", resumeToken);
                yield return new RunSuspended(resumeToken, "In attesa di approvazione umana", lastResponseId);
                yield break;
            }

            turn++;
            yield return new TurnStarted(turn, maxTurns);
            _logger.LogDebug("Agent turn {Turn}/{Max} — submitting tool outputs", turn, maxTurns);

            var outputs = dispatched.Select(d => AiFunctionCallOutput.From(d.CallId, d.OutputJson));

            RunError? loopError = null;
            try
            {
                response = await _client.SubmitFunctionCallOutputsAsync(
                    response.Id!, outputs, agentOptions, ct);
                lastResponseId = response.Id ?? lastResponseId;
            }
            catch (OperationCanceledException)
            {
                loopError = new RunError("La richiesta è stata annullata.", AgentRunStatus.Cancelled, lastResponseId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "API error on turn {Turn}", turn);
                loopError = new RunError("Errore nella comunicazione con il servizio AI.", AgentRunStatus.Error, lastResponseId);
            }

            if (loopError is not null)
            {
                yield return loopError;
                yield break;
            }
        }
    }

    // ─── Dispatch helpers ────────────────────────────────────────────────────

    /// <summary>Dispatches a tool call and returns both decision and result.</summary>
    private async Task<(ToolApprovalDecision Decision, ToolDispatchResult Result)> DispatchWithDecisionAsync(
        AiToolCall toolCall, bool untrustedContentTainted, CancellationToken ct)
    {
        if (!_toolMap.TryGetValue(toolCall.FunctionName, out var tool))
        {
            _logger.LogWarning("Unknown tool call: {FunctionName}", toolCall.FunctionName);
            return (ToolApprovalDecision.Denied, UnknownToolResult(toolCall));
        }

        using var activity = OmniActivitySource.Source.StartActivity($"ExecuteTool: {tool.ToolName}");
        activity?.SetTag("tool.name", tool.ToolName);

        // Capability token (T-08.2.2, Passo 2/Vincolo): verificato ad OGNI dispatch, non solo alla
        // costruzione del profilo — un profilo senza token (run radice/non delegato) non è soggetto
        // a questo controllo. Prima della strategia di approvazione: un token scaduto/non valido è
        // un rifiuto strutturale, non una decisione dell'host da poter override-are.
        if (_profile?.Token is { } token && _tokenService is not null && !_tokenService.Authorizes(token, tool.ToolName))
        {
            _logger.LogWarning("Tool '{ToolName}' negato dal capability token (scaduto, firma non valida o tool non incluso).", tool.ToolName);
            activity?.SetTag("tool.token_denied", true);
            return (ToolApprovalDecision.Denied, TokenDeniedResult(toolCall, tool.ToolName));
        }

        var decision = await _executionStrategy.RequestApprovalAsync(
            tool.ToolName, toolCall.ArgumentsJson, ct);

        if (decision == ToolApprovalDecision.Suspend)
        {
            _logger.LogInformation("Tool '{ToolName}' execution suspended by strategy", tool.ToolName);
            activity?.SetTag("tool.suspended", true);
            return (ToolApprovalDecision.Suspend, SuspendedResult(toolCall, tool.ToolName));
        }

        if (decision == ToolApprovalDecision.Denied)
        {
            _logger.LogInformation("Tool '{ToolName}' execution denied by strategy", tool.ToolName);
            activity?.SetTag("tool.denied", true);
            return (ToolApprovalDecision.Denied, DeniedResult(toolCall, tool.ToolName));
        }

        ToolDispatchResult result;
        using (AgentToolExecutionContext.Enter(new AgentToolExecutionScope(_profile?.Name ?? "default", [.. _toolMap.Keys], untrustedContentTainted, _profile?.Token)))
            result = await tool.ExecuteAsync(toolCall, ct);

        _logger.LogInformation(
            "Tool {ToolName} result: validation={ValidationStatus}, elapsed={ElapsedMs}ms, output={Output}",
            result.LogEntry.ToolName,
            result.LogEntry.ValidationStatus,
            (long?)result.LogEntry.Elapsed?.TotalMilliseconds,
            TruncateStr(result.OutputJson, 500));

        // Post-execution suspension: tool (e.g. DelegateToAgentTool) detected a child suspension.
        if (result.RequestsSuspension)
        {
            _logger.LogInformation("Tool '{ToolName}' requested parent suspension after execution", tool.ToolName);
            return (ToolApprovalDecision.Suspend, result);
        }

        return (ToolApprovalDecision.Approved, result);
    }

    /// <summary>Executes a tool directly, bypassing the approval gate (used during resume).</summary>
    private async Task<ToolDispatchResult> ExecuteApprovedToolAsync(
        AiToolCall toolCall, bool untrustedContentTainted, CancellationToken ct)
    {
        if (!_toolMap.TryGetValue(toolCall.FunctionName, out var tool))
        {
            _logger.LogWarning("Unknown tool call on resume: {FunctionName}", toolCall.FunctionName);
            return UnknownToolResult(toolCall);
        }

        using var activity = OmniActivitySource.Source.StartActivity($"ExecuteTool: {tool.ToolName}");
        activity?.SetTag("tool.name", tool.ToolName);
        activity?.SetTag("tool.resumed", true);

        // Stesso gate del percorso non sospeso (T-08.2.2, Vincolo "nessun tool eseguibile senza
        // token valido nel percorso delegato") — il resume rappresenta l'approvazione umana della
        // sospensione, non una prova di validità del token, che va ricontrollato comunque.
        if (_profile?.Token is { } token && _tokenService is not null && !_tokenService.Authorizes(token, tool.ToolName))
        {
            _logger.LogWarning("Tool '{ToolName}' negato dal capability token al resume (scaduto, firma non valida o tool non incluso).", tool.ToolName);
            activity?.SetTag("tool.token_denied", true);
            return TokenDeniedResult(toolCall, tool.ToolName);
        }

        ToolDispatchResult result;
        using (AgentToolExecutionContext.Enter(new AgentToolExecutionScope(_profile?.Name ?? "default", [.. _toolMap.Keys], untrustedContentTainted, _profile?.Token)))
            result = await tool.ExecuteAsync(toolCall, ct);

        _logger.LogDebug(
            "Tool {ToolName} resumed: validation={ValidationStatus}, elapsed={ElapsedMs}ms",
            result.LogEntry.ToolName,
            result.LogEntry.ValidationStatus,
            (long?)result.LogEntry.Elapsed?.TotalMilliseconds);

        return result;
    }

    // ─── Static result builders ──────────────────────────────────────────────

    private static ToolDispatchResult UnknownToolResult(AiToolCall toolCall) =>
        new(toolCall.CallId,
            $"{{\"error\":\"UNKNOWN_TOOL\",\"name\":\"{toolCall.FunctionName}\"}}",
            new ToolCallLogEntry(
                toolCall.FunctionName, toolCall.ArgumentsJson,
                ToolCallValidationStatus.Blocked,
                BlockReason: $"Tool '{toolCall.FunctionName}' non riconosciuto.",
                null, null, null, null,
                ToolName: toolCall.FunctionName));

    private static ToolDispatchResult TokenDeniedResult(AiToolCall toolCall, string toolName) =>
        new(toolCall.CallId,
            $"{{\"error\":\"CAPABILITY_TOKEN_DENIED\",\"name\":\"{toolName}\"}}",
            new ToolCallLogEntry(
                toolName, toolCall.ArgumentsJson,
                ToolCallValidationStatus.Blocked,
                BlockReason: "Capability token scaduto, non valido o non comprende questo tool.",
                null, null, null, null,
                ToolName: toolName));

    private static ToolDispatchResult DeniedResult(AiToolCall toolCall, string toolName) =>
        new(toolCall.CallId,
            $"{{\"error\":\"DENIED\",\"name\":\"{toolName}\"}}",
            new ToolCallLogEntry(
                toolName, toolCall.ArgumentsJson,
                ToolCallValidationStatus.Blocked,
                BlockReason: "Esecuzione negata dalla strategia di approvazione.",
                null, null, null, null,
                ToolName: toolName));

    private static ToolDispatchResult SuspendedResult(AiToolCall toolCall, string toolName) =>
        new(toolCall.CallId,
            $"{{\"status\":\"SUSPENDED\",\"name\":\"{toolName}\"}}",
            new ToolCallLogEntry(
                toolName, toolCall.ArgumentsJson,
                ToolCallValidationStatus.Blocked,
                BlockReason: "Esecuzione sospesa in attesa di approvazione asincrona.",
                null, null, null, null,
                ToolName: toolName));

    private static AiUsage? Accumulate(AiUsage? a, AiUsage? b)
    {
        if (b is null) return a;
        if (a is null) return b;
        return new AiUsage { InputTokens = a.InputTokens + b.InputTokens, OutputTokens = a.OutputTokens + b.OutputTokens };
    }

    // ─── RT-4: text-prepend reconstruction helpers ───────────────────────────

    /// <summary>
    /// Ricostruisce un prompt testuale partendo dallo snapshot in-memory e dai risultati
    /// delle tool call appena approvate. Usato quando SubmitFunctionCallOutputsAsync fallisce
    /// con HTTP 400 (sessione OpenAI scaduta).
    /// </summary>
    private static string BuildPromptFromSnapshot(
        AgentStateSnapshot snapshot,
        IReadOnlyList<ToolDispatchResult> approvedResults)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Contesto conversazione ripristinata");
        sb.AppendLine("La connessione con il provider AI è scaduta (sessione non più valida).");
        sb.AppendLine("Di seguito il riepilogo completo di ciò che è stato fatto:");
        sb.AppendLine();

        if (snapshot.ToolCallLog.Count > 0)
        {
            sb.AppendLine("## Tool già eseguiti in questo run:");
            foreach (var entry in snapshot.ToolCallLog)
            {
                var ok = entry.ValidationStatus == ToolCallValidationStatus.Allowed ? "✓" : "✗";
                sb.Append($"- [{ok}] {entry.ToolName}");
                if (!string.IsNullOrWhiteSpace(entry.ErrorMessage))
                    sb.Append($" — errore: {entry.ErrorMessage}");
                sb.AppendLine();
            }
            sb.AppendLine();
        }

        if (approvedResults.Count > 0)
        {
            sb.AppendLine("## Operazioni appena approvate ed eseguite:");
            foreach (var result in approvedResults)
            {
                // Tappa 1.2b: `ToolName` è string non-nullable
                // (default ""), quindi `?? result.CallId` non scattava mai su un tool che dimentica di
                // valorizzarlo in un ErrorResult — il riepilogo testuale mostrava un nome vuoto.
                var nomeStrumento = result.LogEntry.ToolName is { Length: > 0 } t
                    ? t
                    : snapshot.PendingToolCalls.FirstOrDefault(tc => tc.CallId == result.CallId)?.FunctionName ?? result.CallId;
                sb.AppendLine($"- Tool: {nomeStrumento}");
                if (!string.IsNullOrWhiteSpace(result.OutputJson) && result.OutputJson != "{}")
                {
                    var summary = result.OutputJson.Length > 500
                        ? result.OutputJson[..500] + "…"
                        : result.OutputJson;
                    sb.AppendLine($"  Risultato: {summary}");
                }
            }
            sb.AppendLine();
        }

        var userContent = snapshot.Messages
            .Where(m => m.Role == AiMessageRole.User && !string.IsNullOrWhiteSpace(m.Content))
            .Select(m => m.Content!)
            .LastOrDefault();

        if (userContent is not null)
        {
            sb.AppendLine("## Richiesta originale dell'utente:");
            sb.AppendLine(userContent);
            sb.AppendLine();
        }

        sb.AppendLine("---");
        sb.AppendLine("L'utente ha APPROVATO le operazioni sospese. I risultati sopra sono confermati.");
        sb.AppendLine("Continua il task partendo da questi risultati. NON ripetere operazioni già completate con successo.");

        return sb.ToString();
    }

    /// <summary>
    /// Ricostruisce un prompt testuale a partire dagli eventi del run (da IRunHistoryReader).
    /// Usato quando lo snapshot è assente (Worker riavviato) ma il log degli eventi è disponibile.
    /// </summary>
    private static string BuildPromptFromEvents(IReadOnlyList<RunHistoryEntry> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Contesto run ripristinato (Worker riavviato)");
        sb.AppendLine("La sessione Worker è stata riavviata. Di seguito la cronologia degli eventi disponibile:");
        sb.AppendLine();

        var dispatched = entries.Where(e => e.Kind == "ToolDispatched").ToList();
        var suspended = entries.FirstOrDefault(e => e.Kind == "RunSuspended");

        if (dispatched.Count > 0)
        {
            sb.AppendLine("## Tool chiamati durante il run:");
            foreach (var entry in dispatched)
            {
                sb.Append($"- {entry.ToolName}");
                if (!string.IsNullOrWhiteSpace(entry.ArgsJson) && entry.ArgsJson != "{}")
                {
                    var preview = entry.ArgsJson.Length > 200
                        ? entry.ArgsJson[..200] + "…"
                        : entry.ArgsJson;
                    sb.Append($" → {preview}");
                }
                sb.AppendLine();
            }
            sb.AppendLine();
        }

        if (suspended is not null)
        {
            sb.AppendLine("## Sospensione:");
            sb.AppendLine($"Il run è stato sospeso per: {suspended.TextContent ?? "approvazione richiesta"}");
            sb.AppendLine();
        }

        sb.AppendLine("---");
        sb.AppendLine("L'utente ha APPROVATO l'operazione sospesa. Il Worker è stato riavviato.");
        sb.AppendLine("Riprendi il task dal punto in cui si era fermato: esegui l'operazione che era stata approvata.");
        sb.AppendLine("Usa get_task per recuperare il contesto del task se necessario, poi procedi.");

        return sb.ToString();
    }

    private static string TruncateStr(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";
}
