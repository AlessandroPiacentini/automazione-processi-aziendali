using System.Text.Json;
using GECO.Omni.Mcp.Abstractions;

namespace GECO.Omni.Mcp.Core.Server;

/// <summary>
/// Server-side <c>initialize</c> request handler. Negotiates protocol version,
/// declares server capabilities, and returns server info.
/// </summary>
public sealed class McpInitializeHandshake
{
    /// <summary>MCP spec version this implementation targets.</summary>
    public const string PreferredProtocolVersion = "2025-06-18";

    private readonly McpServerInfo _serverInfo;
    private readonly McpServerCapabilities _capabilities;
    private readonly Func<string?>? _instructionsProvider;
    private readonly Func<IMcpServerSession, string?>? _sessionInstructionsProvider;
    private readonly Lazy<string?> _instructions;

    /// <param name="serverInfo">Name/version advertised to the client.</param>
    /// <param name="capabilities">Feature groups the server supports.</param>
    /// <param name="instructionsProvider">
    /// Optional factory for the <c>instructions</c> field of the initialize result — free-form
    /// text the client uses to contextualise the model about this server (MCP spec). Invoked
    /// lazily on the first <c>initialize</c> (not in the constructor) so the composition root
    /// can build it from services that only exist once the DI container is complete. The
    /// result is cached for the lifetime of the handshake.
    /// </param>
    /// <param name="sessionInstructionsProvider">
    /// Testo aggiuntivo che vale solo per <i>quella</i> sessione, accodato alla parte comune.
    /// <para>
    /// Non sostituisce il provider condiviso e non ne annulla la cache: la parte cara da
    /// costruire resta calcolata una volta sola per processo, e questa aggiunge ciò che dipende
    /// da chi si sta collegando — tipicamente il sistema che quella sessione ha già scelto sulla
    /// URL di connessione. Senza, una sessione che parte già configurata riceverebbe istruzioni
    /// che le dicono di configurarsi.
    /// </para>
    /// </param>
    public McpInitializeHandshake(
        McpServerInfo serverInfo,
        McpServerCapabilities capabilities,
        Func<string?>? instructionsProvider = null,
        Func<IMcpServerSession, string?>? sessionInstructionsProvider = null)
    {
        _serverInfo                  = serverInfo;
        _capabilities                = capabilities;
        _instructionsProvider        = instructionsProvider;
        _sessionInstructionsProvider = sessionInstructionsProvider;
        _instructions                = new Lazy<string?>(BuildInstructions, isThreadSafe: true);
    }

    /// <summary>
    /// Le istruzioni per una sessione: la parte comune più l'eventuale coda che la riguarda.
    /// </summary>
    private string? InstructionsFor(IMcpServerSession session)
    {
        var comuni = _instructions.Value;
        if (_sessionInstructionsProvider is null) return comuni;

        string? coda;
        try { coda = _sessionInstructionsProvider(session); }
        catch { return comuni; } // stessa regola della parte comune: mai far fallire l'handshake

        if (string.IsNullOrWhiteSpace(coda)) return comuni;
        return string.IsNullOrWhiteSpace(comuni) ? coda : comuni + "\n\n" + coda;
    }

    private string? BuildInstructions()
    {
        if (_instructionsProvider is null) return null;
        try
        {
            var text = _instructionsProvider();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch
        {
            // Instructions are an optimisation, never a reason to fail the handshake:
            // a client that cannot initialize loses every tool.
            return null;
        }
    }

    public InitializeResult Handle(JsonElement @params, IMcpServerSession session)
    {
        if (@params.ValueKind != JsonValueKind.Object)
            throw McpException.InvalidParams("initialize expects an object payload");

        var clientProtocol = @params.TryGetProperty("protocolVersion", out var pv) && pv.ValueKind == JsonValueKind.String
            ? pv.GetString()
            : null;
        var negotiated = clientProtocol ?? PreferredProtocolVersion;

        if (@params.TryGetProperty("clientInfo", out var ci) && ci.ValueKind == JsonValueKind.Object)
        {
            var name    = ci.TryGetProperty("name",    out var n) ? n.GetString() : null;
            var version = ci.TryGetProperty("version", out var v) ? v.GetString() : null;
            if (name is not null && version is not null && session is MutableMcpServerSession mss)
                mss.SetClientInfo(new McpClientInfo(name, version), negotiated);
        }

        return new InitializeResult(negotiated, _capabilities, _serverInfo, InstructionsFor(session));
    }
}

/// <summary>
/// Payload of the <c>initialize</c> response. <see cref="Instructions"/> is optional per the
/// MCP spec and omitted from the wire when null (the codec ignores nulls).
/// </summary>
public sealed record InitializeResult(
    string ProtocolVersion,
    McpServerCapabilities Capabilities,
    McpServerInfo ServerInfo,
    string? Instructions = null);

/// <summary>
/// Default mutable session used by the server runtime. Tools should depend on
/// <see cref="IMcpServerSession"/> not this concrete type.
/// </summary>
public sealed class MutableMcpServerSession : IMcpServerSession
{
    public string SessionId { get; }
    public IMcpPrincipal? Principal { get; set; }
    public McpClientInfo? ClientInfo { get; private set; }
    public string ProtocolVersion { get; private set; } = McpInitializeHandshake.PreferredProtocolVersion;
    public IDictionary<string, object?> Items { get; } = new Dictionary<string, object?>();

    public MutableMcpServerSession(string? sessionId = null)
    {
        SessionId = sessionId ?? Guid.NewGuid().ToString("N");
    }

    internal void SetClientInfo(McpClientInfo info, string protocolVersion)
    {
        ClientInfo      = info;
        ProtocolVersion = protocolVersion;
    }
}
