namespace GECO.Omni.Tools.Hil;

/// <summary>
/// Provides the current run context to HIL tools (TraceId / ResumeToken / TenantId / TaskId).
/// Implementation is Scoped — one instance per agent run; the consumer populates it
/// before invoking the orchestrator. Twin pattern of <c>IVectorStoreContextAccessor</c>
/// and <c>IBrowserPageContextAccessor</c>.
/// </summary>
public interface IHilContextAccessor
{
    /// <summary>The context for the current run. Empty defaults if never set.</summary>
    HilContext Current { get; }

    /// <summary>Replaces the current context. Called by the consumer before each run.</summary>
    void Set(HilContext ctx);

    /// <summary>Resets to empty defaults. Called at end of run.</summary>
    void Clear();
}

/// <summary>
/// Runtime context injected by the consumer before each agent run.
/// Contains the identifiers needed to create/resume AgentQuestions.
/// </summary>
public sealed class HilContext
{
    public string TraceId     { get; set; } = string.Empty;
    public string ResumeToken { get; set; } = string.Empty;
    public string TenantId    { get; set; } = string.Empty;
    public string? TaskId     { get; set; }
}
