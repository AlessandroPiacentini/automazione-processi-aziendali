namespace GECO.Omni.Memory;

/// <summary>
/// Input to the distillation pipeline. Contains the conversation to be analysed
/// and the tenant context needed to write the extracted facts.
/// </summary>
/// <param name="TenantId">Target tenant for the extracted facts.</param>
/// <param name="UserId">User who participated in the conversation.</param>
/// <param name="ProjectId">Optional project context.</param>
/// <param name="RunId">TraceId of the completed agent run. Used for idempotency.</param>
/// <param name="Messages">Full conversation history to distil.</param>
/// <param name="ContextHints">Optional additional hints forwarded to the distillation prompt.</param>
public sealed record ConsolidationContext(
    string TenantId,
    string UserId,
    string? ProjectId,
    string RunId,
    IReadOnlyList<MemoryConversationMessage> Messages,
    IReadOnlyDictionary<string, string>? ContextHints = null);
