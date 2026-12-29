using GECO.Omni.Abstractions;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Core;

public enum ToolBatchStatus { Completed, Suspended }

/// <summary>
/// Risultato del dispatch in batch di un gruppo di tool call.
/// <see cref="Status"/> indica se il batch è terminato normalmente o se un tool ha
/// richiesto sospensione; <see cref="SuspendedCall"/> identifica la chiamata che ha
/// scatenato la sospensione.
/// </summary>
public sealed record ToolBatchResult(
    ToolBatchStatus Status,
    IReadOnlyList<ToolDispatchResult> Dispatched,
    AiToolCall? SuspendedCall);

/// <summary>
/// Smista le tool call provenienti dal modello alla corretta implementazione <see cref="IAgentTool"/>.
/// Prima di ogni esecuzione consulta <see cref="IToolExecutionStrategy"/> (approvazione interattiva
/// desktop, auto-approve server-side o suspend per scenari durable) e apre un'<c>Activity</c>
/// OpenTelemetry per la tracciatura.
/// </summary>
public sealed class AgentToolDispatcher
{
    private readonly IReadOnlyDictionary<string, IAgentTool> _tools;
    private readonly IToolExecutionStrategy _executionStrategy;
    private readonly ILogger<AgentToolDispatcher> _logger;

    public AgentToolDispatcher(
        IEnumerable<IAgentTool> tools,
        IToolExecutionStrategy executionStrategy,
        ILogger<AgentToolDispatcher> logger)
    {
        _tools = tools.ToDictionary(t => t.ToolName, StringComparer.OrdinalIgnoreCase);
        _executionStrategy = executionStrategy;
        _logger = logger;
    }

    /// <summary>Restituisce tutte le istanze di tool registrate.</summary>
    public IReadOnlyList<IAgentTool> GetAllTools() => [.. _tools.Values];

    /// <summary>Restituisce le definizioni dei soli tool abilitati.</summary>
    public IReadOnlyList<AiTool> GetAllDefinitions() =>
        _tools.Values
              .Where(t => t.IsEnabled())
              .Select(t => (AiTool)t.GetDefinition())
              .ToList();

    /// <summary>
    /// Esegue il dispatch di una singola tool call con gate di approvazione e telemetria.
    /// Se la strategia restituisce <see cref="ToolApprovalDecision.Suspend"/>, il risultato
    /// ha OutputJson con status SUSPENDED ma non viene sollevata alcuna eccezione.
    /// Per la gestione durable del suspend usare <see cref="DispatchBatchAsync"/>.
    /// </summary>
    public async Task<ToolDispatchResult> DispatchAsync(
        AiToolCall toolCall, CancellationToken ct = default)
    {
        var (_, result) = await TryDispatchInternalAsync(toolCall, ct);
        return result;
    }

    /// <summary>
    /// Esegue il dispatch in parallelo di un gruppo di tool call. Se uno qualsiasi dei tool
    /// restituisce <see cref="ToolApprovalDecision.Suspend"/>, il metodo restituisce
    /// <see cref="ToolBatchStatus.Suspended"/> — ma solo DOPO che ogni tool call del batch ha
    /// concluso: nessuno tronca i fratelli ancora in volo (correzione 31 agosto 2026, "la race del
    /// dispatch parallelo", stessa forma di <see cref="AgentOrchestrator.RunLoopAsync"/>). La
    /// sospensione impedisce nuovi dispatch nel PROSSIMO batch, non uccide lavoro già in corso in
    /// questo.
    /// </summary>
    public async Task<ToolBatchResult> DispatchBatchAsync(
        IReadOnlyList<AiToolCall> toolCalls, CancellationToken ct = default)
    {
        var dispatched = new ToolDispatchResult?[toolCalls.Count];
        AiToolCall? suspendedCall = null;

        var tasks = toolCalls.Select((tc, i) => Task.Run(async () =>
        {
            var (decision, result) = await TryDispatchInternalAsync(tc, ct);
            dispatched[i] = result;

            if (decision == ToolApprovalDecision.Suspend)
                Interlocked.CompareExchange(ref suspendedCall, tc, null);
        })).ToList();

        await Task.WhenAll(tasks);

        var completed = dispatched
            .Where(d => d is not null)
            .Select(d => d!)
            .ToList();

        return suspendedCall is not null
            ? new ToolBatchResult(ToolBatchStatus.Suspended, completed, suspendedCall)
            : new ToolBatchResult(ToolBatchStatus.Completed, completed, null);
    }

    // ─── Internals ──────────────────────────────────────────────────────────

    private async Task<(ToolApprovalDecision Decision, ToolDispatchResult Result)> TryDispatchInternalAsync(
        AiToolCall toolCall, CancellationToken ct)
    {
        if (!_tools.TryGetValue(toolCall.FunctionName, out var tool))
        {
            _logger.LogWarning("Unknown tool call: {FunctionName}", toolCall.FunctionName);
            return (ToolApprovalDecision.Denied, UnknownToolResult(toolCall));
        }

        using var activity = OmniActivitySource.Source.StartActivity($"ExecuteTool: {tool.ToolName}");
        activity?.SetTag("tool.name", tool.ToolName);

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

        var truncatedArgs = toolCall.ArgumentsJson.Length > 200
            ? toolCall.ArgumentsJson[..200] + "…"
            : toolCall.ArgumentsJson;

        _logger.LogInformation(
            "[TOOL] {ToolName} → args={Args}",
            tool.ToolName, truncatedArgs);

        var result = await tool.ExecuteAsync(toolCall, ct);

        _logger.LogInformation(
            "[TOOL] {ToolName} completed: validation={ValidationStatus}, docs={DocumentCount}, elapsed={ElapsedMs}ms{Error}",
            result.LogEntry.ToolName,
            result.LogEntry.ValidationStatus,
            result.LogEntry.DocumentCount,
            (long?)result.LogEntry.Elapsed?.TotalMilliseconds,
            result.LogEntry.ErrorMessage is { } err ? $", error={err}" : "");

        return (ToolApprovalDecision.Approved, result);
    }

    private static ToolDispatchResult UnknownToolResult(AiToolCall toolCall) =>
        new(toolCall.CallId,
            $"{{\"error\":\"UNKNOWN_TOOL\",\"name\":\"{toolCall.FunctionName}\"}}",
            new ToolCallLogEntry(
                toolCall.FunctionName, toolCall.ArgumentsJson,
                ToolCallValidationStatus.Blocked,
                BlockReason: $"Tool '{toolCall.FunctionName}' non riconosciuto.",
                null, null, null, null,
                ToolName: toolCall.FunctionName));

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
}
