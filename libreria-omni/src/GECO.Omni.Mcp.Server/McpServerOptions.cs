using GECO.Omni.Mcp.Abstractions;

namespace GECO.Omni.Mcp.Server;

/// <summary>Options for the MCP server runtime.</summary>
public sealed class McpServerOptions
{
    public string Name { get; set; } = "geco-omni-mcp";
    public string Version { get; set; } = "1.0.0";

    /// <summary>How long to wait for in-flight tool calls to drain on shutdown.</summary>
    public TimeSpan ShutdownGraceTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Feature groups advertised during <c>initialize</c>. Defaults to tools-only.
    /// Hosts that also serve resources/prompts override this so every transport in the
    /// process advertises the same set.
    /// </summary>
    public McpServerCapabilities Capabilities { get; set; } = DefaultCapabilities;

    /// <summary>
    /// Optional factory for the <c>instructions</c> field of the initialize result. Invoked
    /// lazily on the first <c>initialize</c>, so it may resolve services from the built
    /// container. See <see cref="GECO.Omni.Mcp.Core.Server.McpInitializeHandshake"/>.
    /// </summary>
    public Func<string?>? InstructionsProvider { get; set; }

    /// <summary>
    /// Coda alle istruzioni che vale solo per la sessione indicata, accodata a
    /// <see cref="InstructionsProvider"/>. Serve ai server dove due sessioni collegate alla
    /// stessa porta non hanno lo stesso sistema davanti.
    /// </summary>
    public Func<Abstractions.IMcpServerSession, string?>? SessionInstructionsProvider { get; set; }

    /// <summary>Tools-only capability set — the baseline every Omni MCP host supports.</summary>
    public static McpServerCapabilities DefaultCapabilities { get; } = new(
        Tools:     new McpFeatureCapability(false),
        Resources: null,
        Prompts:   null,
        Logging:   null);

    public McpServerInfo ToServerInfo() => new(Name, Version);
}
