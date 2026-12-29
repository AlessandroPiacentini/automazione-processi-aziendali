using GECO.Omni.Mcp.Abstractions;

namespace GECO.Omni.Mcp.Server.Security;

/// <summary>
/// Capability-based policy gate. Decisions are driven by the tool's annotation
/// hints — <c>readOnlyHint</c>, <c>destructiveHint</c>, and a custom
/// <c>requiredCapabilities</c> claim list. The gate compares the required
/// capabilities against the connecting principal's claims/roles.
/// </summary>
public sealed class CapabilityPolicyGate : IPolicyGate
{
    private readonly CapabilityPolicyOptions _options;

    public CapabilityPolicyGate(CapabilityPolicyOptions options) => _options = options;

    public ValueTask AuthorizeAsync(IMcpServerTool tool, IMcpServerSession session, CancellationToken ct)
    {
        var ann = tool.Annotations;
        var isDestructive = ann.TryGetValue("destructiveHint", out var dh) && dh is true;
        var isReadOnly    = ann.TryGetValue("readOnlyHint",    out var ro) && ro is true;

        if (isDestructive && !_options.AllowDestructive)
            throw new PolicyDeniedException(tool.Name, "Destructive tools are disabled by policy");

        if (!isReadOnly && _options.ReadOnlyOnly)
            throw new PolicyDeniedException(tool.Name, "Profile permits read-only tools only");

        if (ann.TryGetValue("requiredCapabilities", out var rc) && rc is IEnumerable<object?> caps)
        {
            var required = caps.OfType<string>().ToArray();
            var have     = session.Principal?.Claims.Keys.ToHashSet(StringComparer.Ordinal)
                            ?? new HashSet<string>(StringComparer.Ordinal);
            var missing  = required.Where(c => !have.Contains(c)).ToArray();
            if (missing.Length > 0)
                throw new PolicyDeniedException(tool.Name,
                    $"Missing required capabilities: {string.Join(", ", missing)}");
        }

        return ValueTask.CompletedTask;
    }
}

public sealed class CapabilityPolicyOptions
{
    /// <summary>When false, any tool with <c>destructiveHint=true</c> is denied.</summary>
    public bool AllowDestructive { get; set; }

    /// <summary>When true, only tools with <c>readOnlyHint=true</c> are permitted.</summary>
    public bool ReadOnlyOnly { get; set; }
}
