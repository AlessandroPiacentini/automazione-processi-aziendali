using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Workforce.Runtime.ClaudeCode;

/// <summary>
/// Lato server dell'hook <c>PreToolUse</c> (ADR-005, doc 08 §3): riceve il payload che Claude Code passa all'hook (inoltrato
/// da <c>GECO.Omni.Workforce.HookRelay</c>), risolve <b>dalla sessione</b> chi lo chiede, interroga il
/// <see cref="IPolicyEngine"/> e risponde nel formato che Claude Code si aspetta. L'host (Node Agent) lo espone su HTTP locale.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Ogni dubbio è una negazione: payload illeggibile, sessione sconosciuta, evento diverso da <c>PreToolUse</c>, errore del PolicyEngine.</item>
/// <item>L'identità non si legge mai dal payload (che viene da un processo dove gira l'agente): solo da <see cref="IAgentSessionRegistry"/>.</item>
/// <item>Quando il PolicyEngine consente, la risposta <b>non</b> contiene <c>permissionDecision: allow</c>, che scavalcherebbe i
/// permessi statici del settings: contiene <c>{}</c>, e la tool call passa solo se la consentono anche quelli. I due livelli
/// devono essere d'accordo.</item>
/// </list>
/// </remarks>
public sealed class ClaudeCodePreToolUseHandler
{
    /// <summary>Dimensione massima del payload accettato.</summary>
    public const int MaxPayloadBytes = 1024 * 1024;

    private readonly IAgentSessionRegistry _sessions;
    private readonly IPolicyEngine _policy;
    private readonly ILogger<ClaudeCodePreToolUseHandler>? _logger;

    /// <summary>Crea l'handler.</summary>
    public ClaudeCodePreToolUseHandler(IAgentSessionRegistry sessions, IPolicyEngine policy, ILogger<ClaudeCodePreToolUseHandler>? logger = null)
    {
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _logger = logger;
    }

    /// <summary>Valuta il payload e restituisce il corpo JSON della risposta all'hook (sempre un JSON valido).</summary>
    public async Task<string> HandleAsync(ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        if (payload.Length == 0 || payload.Length > MaxPayloadBytes)
            return Deny("Payload dell'hook vuoto o troppo grande.");

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(payload);
        }
        catch (JsonException)
        {
            return Deny("Payload dell'hook non leggibile.");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Deny("Payload dell'hook non leggibile.");
            if (Str(root, "hook_event_name") != "PreToolUse")
                return Deny("Evento dell'hook inatteso.");
            if (!Guid.TryParse(Str(root, "session_id"), out var sessionId))
                return Deny("Sessione mancante.");
            var toolName = Str(root, "tool_name");
            if (string.IsNullOrWhiteSpace(toolName))
                return Deny("Tool mancante.");

            var identity = _sessions.Resolve(sessionId)?.Identity;
            if (identity is null)
            {
                _logger?.LogWarning("Tool call da una sessione non registrata {Session}: negata", sessionId);
                return Deny("Sessione non registrata: nessun agente può usare tool fuori da un turno assegnato.");
            }

            var input = root.TryGetProperty("tool_input", out var ti) ? ti.Clone() : default;
            ToolCallDecision decision;
            try
            {
                decision = await _policy.EvaluateToolCallAsync(new ToolCallRequest(identity, sessionId, toolName, input, Str(root, "tool_use_id"), ResolvedPaths(root)), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger?.LogError(ex, "PolicyEngine in errore su {Tool} di {Agent}: negata", toolName, identity.AgentId);
                return Deny("Errore del PolicyEngine: la tool call è negata.");
            }

            return decision.Verdict == ToolCallVerdict.Allow ? NoDecision : Deny(decision.Reason);
        }
    }

    /// <summary>
    /// I percorsi reali (link risolti) che il relay dell'hook, sul nodo, allega con <c>geco_resolved_paths</c>. Servono solo a RESTRINGERE: il PolicyEngine controlla sempre anche il percorso
    /// scritto dall'agente. Un campo assente o malformato vale «nessuna informazione in più».
    /// </summary>
    private static Dictionary<string, string>? ResolvedPaths(JsonElement root)
    {
        if (!root.TryGetProperty("geco_resolved_paths", out var element) || element.ValueKind != JsonValueKind.Object)
            return null;
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() is { Length: > 0 } value)
                map[property.Name] = value;
        }
        return map.Count == 0 ? null : map;
    }

    /// <summary>La risposta che lascia decidere ai permessi statici (usata quando il PolicyEngine consente).</summary>
    public const string NoDecision = "{}";

    /// <summary>La risposta di negazione per <paramref name="reason"/>.</summary>
    public static string Deny(string reason)
    {
        var output = new JsonObject
        {
            ["hookSpecificOutput"] = new JsonObject
            {
                ["hookEventName"] = "PreToolUse",
                ["permissionDecision"] = "deny",
                ["permissionDecisionReason"] = string.IsNullOrWhiteSpace(reason) ? "Negata dal PolicyEngine." : reason,
            },
        };
        return output.ToJsonString();
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
