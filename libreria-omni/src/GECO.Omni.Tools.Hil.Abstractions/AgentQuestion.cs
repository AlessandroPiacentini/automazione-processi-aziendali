namespace GECO.Omni.Tools.Hil;

/// <summary>
/// A question posed by an agent to a human user.
/// The agent suspends until the user answers or the question expires.
/// </summary>
public sealed class AgentQuestion
{
    public string QuestionId   { get; init; } = default!;
    public string ToolCallId   { get; init; } = default!;
    public string TraceId      { get; init; } = default!;
    public string ResumeToken  { get; init; } = default!;
    public string TenantId     { get; init; } = default!;
    public string? TaskId      { get; init; }
    public string QuestionText { get; init; } = default!;
    public AgentQuestionStatus Status  { get; set; } = AgentQuestionStatus.Pending;
    public string? Answer     { get; set; }
    public string? AnsweredBy { get; set; }
    public DateTimeOffset AskedAt    { get; init; } = TimeProvider.System.GetUtcNow();
    public DateTimeOffset ExpiresAt  { get; init; }
    public DateTimeOffset? AnsweredAt { get; set; }
}

public enum AgentQuestionStatus
{
    Pending,
    Answered,
    Expired,
    Cancelled,
}
