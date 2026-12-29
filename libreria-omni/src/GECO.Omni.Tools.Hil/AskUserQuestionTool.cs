using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Tools.Hil;

/// <summary>
/// Agent tool <c>ask_user_question</c>.
/// Creates an AgentQuestion record in storage and signals the orchestrator to suspend
/// via <see cref="ToolDispatchResult.RequestsSuspension"/> = true.
/// The thread is released immediately — no blocking. The run resumes when the user
/// submits an answer via the REST endpoint.
/// </summary>
public sealed class AskUserQuestionTool : IAgentTool
{
    private readonly TimeProvider _time;

    public const string Name = "ask_user_question";
    public string ToolName => Name;

    private static readonly TimeSpan DefaultExpiry = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions SerOpts = new() { WriteIndented = false };
    private static readonly JsonSerializerOptions DeserOpts = new() { PropertyNameCaseInsensitive = true };

    private const string Schema = """
        {
          "type": "object",
          "properties": {
            "question": {
              "type": "string",
              "description": "The question to ask the human. Be specific and include all context needed to answer."
            },
            "context": {
              "type": "string",
              "description": "Optional additional context to show alongside the question."
            }
          },
          "required": ["question"],
          "additionalProperties": false
        }
        """;

    private readonly IAgentQuestionStore _store;
    private readonly IHilContextAccessor _context;
    private readonly ILogger<AskUserQuestionTool> _logger;

    public AskUserQuestionTool(
        IAgentQuestionStore store,
        IHilContextAccessor context,
        ILogger<AskUserQuestionTool> logger, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _store   = store;
        _context = context;
        _logger  = logger;
    }

    public AiFunctionTool GetDefinition() => new()
    {
        Name           = Name,
        Description    = "Pauses execution and asks the human user a question. Use when you need information or a decision that only the user can provide. The run suspends immediately and resumes when the user answers.",
        ParametersJson = Schema,
        Strict         = false,
    };

    public async Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default)
    {
        Args? args;
        try
        {
            args = JsonSerializer.Deserialize<Args>(toolCall.ArgumentsJson, DeserOpts);
            if (string.IsNullOrWhiteSpace(args?.Question))
                return Error(toolCall, "PARSE_ERROR", "Field 'question' is required.");
        }
        catch (Exception ex)
        {
            return Error(toolCall, "PARSE_ERROR", ex.Message);
        }

        // Resume path: check if the human has already answered this exact call.
        var tenantId = _context.Current.TenantId;
        if (string.IsNullOrWhiteSpace(tenantId))
            return Error(toolCall, "NO_TENANT", "Il contesto HIL non porta un tenant: una domanda a una persona richiede un'identità.");
        var existing = await _store.GetByCallIdAsync(tenantId, toolCall.CallId, ct);
        if (existing?.Status == AgentQuestionStatus.Answered && existing.Answer is not null)
        {
            _logger.LogInformation("AgentQuestion answered (resume): {QuestionId} call={CallId}",
                existing.QuestionId, toolCall.CallId);

            var answeredJson = JsonSerializer.Serialize(new
            {
                status   = "answered",
                answer   = existing.Answer,
                answered_by = existing.AnsweredBy,
            }, SerOpts);

            return new ToolDispatchResult(
                CallId:     toolCall.CallId,
                OutputJson: answeredJson,
                LogEntry:   new ToolCallLogEntry(
                    CollectionName:   "agent_questions",
                    FilterJson:       toolCall.ArgumentsJson,
                    ValidationStatus: ToolCallValidationStatus.Allowed,
                    BlockReason:      null,
                    DocumentCount:    1,
                    TotalCount:       1,
                    Elapsed:          null,
                    ErrorMessage:     null,
                    ToolName:         Name),
                RequestsSuspension: false);
        }

        // First call path: create the question and suspend.
        var ctx        = _context.Current;
        var questionId = Guid.NewGuid().ToString("N");

        var question = new AgentQuestion
        {
            QuestionId   = questionId,
            ToolCallId   = toolCall.CallId,
            TraceId      = ctx.TraceId,
            ResumeToken  = ctx.ResumeToken,
            TenantId     = ctx.TenantId,
            TaskId       = ctx.TaskId,
            QuestionText = args.Question,
            ExpiresAt    = _time.GetUtcNow().Add(DefaultExpiry),
        };

        try
        {
            await _store.UpsertAsync(question, ct);
            _logger.LogInformation("AgentQuestion created: {QuestionId} trace={TraceId}", questionId, ctx.TraceId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist AgentQuestion");
            return Error(toolCall, "STORE_ERROR", ex.Message);
        }

        var outputJson = JsonSerializer.Serialize(new
        {
            status      = "waiting_for_answer",
            question_id = questionId,
            question    = args.Question,
            expires_at  = question.ExpiresAt,
        }, SerOpts);

        return new ToolDispatchResult(
            CallId:            toolCall.CallId,
            OutputJson:        outputJson,
            LogEntry:          new ToolCallLogEntry(
                CollectionName:   "agent_questions",
                FilterJson:       toolCall.ArgumentsJson,
                ValidationStatus: ToolCallValidationStatus.Allowed,
                BlockReason:      null,
                DocumentCount:    1,
                TotalCount:       1,
                Elapsed:          null,
                ErrorMessage:     null,
                ToolName:         Name),
            RequestsSuspension: true,
            // La ripresa rilegge la risposta dallo store (percorso "Resume path" sopra): va rieseguito.
            ReexecuteOnResume: true);
    }

    private static ToolDispatchResult Error(AiToolCall toolCall, string code, string message) =>
        new(toolCall.CallId,
            JsonSerializer.Serialize(new { error = code, message }, SerOpts),
            new ToolCallLogEntry(
                CollectionName:   "agent_questions",
                FilterJson:       toolCall.ArgumentsJson,
                ValidationStatus: ToolCallValidationStatus.ParseError,
                BlockReason:      message,
                DocumentCount:    null,
                TotalCount:       null,
                Elapsed:          null,
                ErrorMessage:     message,
                ToolName:         Name));

    private sealed record Args(
        [property: JsonPropertyName("question")] string  Question,
        [property: JsonPropertyName("context")]  string? Context);
}
