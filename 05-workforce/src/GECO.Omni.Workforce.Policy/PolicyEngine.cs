using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Workforce.Policy;

/// <summary>
/// Il punto di decisione unico sulle tool call (ADR-005, ADR-009). In ordine, e ogni passo che non torna è una negazione:
/// agente noto e in servizio → tool riconosciuto dal catalogo → budget → permessi del manifest (default deny, vince la voce più
/// specifica) → capability <c>critica</c> o azione rischiosa su input esterni → approvazione registrata e legata agli argomenti.
/// Ogni decisione è scritta in audit prima di tornare; se l'audit non scrive, non si procede. Un'eccezione qualsiasi è una negazione.
/// </summary>
public sealed class PolicyEngine : IPolicyEngine, IToolRequirementInspector
{
    private const int MaxLoggedArgumentChars = 4096;

    private readonly IAgentRegistry _agents;
    private readonly CapabilityCatalog _catalog;
    private readonly IApprovalStore _approvals;
    private readonly IBudgetLedger _budget;
    private readonly IWorkforceAudit _audit;
    private readonly IAgentSessionRegistry _sessions;
    private readonly TimeProvider _time;
    private readonly IPauseSwitch? _pause;
    private readonly ILogger<PolicyEngine>? _logger;

    /// <summary>Compone il PolicyEngine con le sue dipendenze.</summary>
    public PolicyEngine(
        IAgentRegistry agents,
        CapabilityCatalog catalog,
        IApprovalStore approvals,
        IBudgetLedger budget,
        IWorkforceAudit audit,
        IAgentSessionRegistry sessions,
        TimeProvider? time = null,
        ILogger<PolicyEngine>? logger = null,
        IPauseSwitch? pause = null)
    {
        _agents = agents ?? throw new ArgumentNullException(nameof(agents));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _approvals = approvals ?? throw new ArgumentNullException(nameof(approvals));
        _budget = budget ?? throw new ArgumentNullException(nameof(budget));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _time = time ?? TimeProvider.System;
        _pause = pause;
        _logger = logger;
    }

    /// <inheritdoc />
    public async ValueTask<ToolCallDecision> EvaluateToolCallAsync(ToolCallRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Verdict verdict;
        try
        {
            verdict = await DecideAsync(request, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogError(ex, "Errore nel valutare {Tool} per {Agent}: negata", request.ToolName, request.Identity.AgentId);
            verdict = Verdict.Deny("Errore interno nel valutare la tool call.", null, "errore interno");
        }

        try
        {
            await WriteAuditAsync(request, verdict, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Chi non riesce ad auditare non procede: una tool call consentita ma non registrata è negata.
            _logger?.LogError(ex, "Audit non scritto per {Tool} di {Agent}: negata", request.ToolName, request.Identity.AgentId);
            return new ToolCallDecision(ToolCallVerdict.Deny, "Audit non disponibile: la tool call non è stata eseguita.");
        }

        return new ToolCallDecision(verdict.Allow ? ToolCallVerdict.Allow : ToolCallVerdict.Deny, verdict.Reason);
    }

    private async ValueTask<Verdict> DecideAsync(ToolCallRequest request, CancellationToken ct)
    {
        if (_pause?.IsPaused(request.Identity.TenantId, request.Identity.AgentId) == true)
            return Verdict.Deny("L'organizzazione è in pausa per decisione del CEO: nessuna tool call.", null, "pausa");

        var agent = _agents.Find(request.Identity.TenantId, request.Identity.AgentId);
        if (agent is null)
            return Verdict.Deny("Agente sconosciuto.", null, "agente non registrato");
        if (agent.State is not (AgentState.Active or AgentState.Probation))
            return Verdict.Deny($"L'agente non è in servizio ({agent.State}).", null, "agente non in servizio");

        var capability = _catalog.Resolve(request.ToolName, request.Input, _sessions.Resolve(request.SessionId)?.WorkspaceRoot, request.ResolvedPaths);
        if (capability is null)
            return Verdict.Deny($"Il tool '{request.ToolName}' non è nel catalogo dei permessi (o i suoi argomenti escono da ciò che è consentito).{HintFor(request.ToolName)}", null, "tool non nel catalogo");

        var now = _time.GetUtcNow();
        if (agent.DailyTokenBudget is { } limit && !capability.Baseline)
        {
            var used = await _budget.GetDailyAsync(request.Identity, now, ct).ConfigureAwait(false);
            if (used.Tokens >= limit)
                return Verdict.Deny("Budget giornaliero esaurito.", capability.Name, "budget esaurito");
        }

        var outcome = Classify(agent, capability, _sessions.Resolve(request.SessionId)?.Trust ?? TrustLevel.ExternalSanitized);
        if (outcome == PermissionOutcome.Denied)
            return Verdict.Deny($"La capability '{capability.Name}' non è consentita a questo agente.", capability.Name, "permesso negato");

        if (outcome == PermissionOutcome.Allowed)
        {
            // Ciò che questo tool restituisce può essere scritto da terzi: la sessione da qui in poi è contaminata.
            if (capability.ExternalSource)
                _sessions.MarkExternal(request.SessionId);
            return Verdict.Permit("Consentita.", capability.Name);
        }

        var argumentsHash = ToolCallHasher.Hash(request.Input);
        var approval = await _approvals.TryConsumeAsync(request.Identity, capability.Name, request.ToolName, argumentsHash, now, ct).ConfigureAwait(false);
        return approval is null
            ? Verdict.Deny($"La capability '{capability.Name}' richiede l'approvazione del CEO: usa request_approval e riprova solo dopo l'esito.", capability.Name, "approvazione mancante", argumentsHash)
            : Verdict.Permit($"Consentita dall'approvazione {approval.Id}.", capability.Name, argumentsHash, approval.Id);
    }

    // Un rifiuto che non dice come adattarsi manda l'agente in tentativi a vuoto: per i tool nativi più usati si indica la forma ammessa.
    private static string HintFor(string tool) => tool switch
    {
        "Bash" => " Bash accetta UN solo comando semplice per volta (dotnet build|test, npm ci|test, git status|diff|log|add|commit -m \"una riga\"): niente &&, ;, |, redirezioni, sostituzioni né percorsi assoluti o con «..». Per creare o modificare file usa Write/Edit.",
        "Read" or "Write" or "Edit" or "MultiEdit" or "Glob" or "Grep" => " I file sono ammessi solo dentro la cartella di lavoro del task (percorsi relativi); .git e .claude non si toccano.",
        _ => string.Empty,
    };

    /// <inheritdoc />
    public ToolRequirement Inspect(AgentIdentity agent, string toolName, JsonElement input, TrustLevel trust)
    {
        ArgumentNullException.ThrowIfNull(agent);
        var record = _agents.Find(agent.TenantId, agent.AgentId);
        if (record is null || record.State is not (AgentState.Active or AgentState.Probation))
            return new ToolRequirement(ToolRequirementKind.NotPermitted, null, null, "Agente sconosciuto o non in servizio.");
        var capability = _catalog.Resolve(toolName, input);
        if (capability is null)
            return new ToolRequirement(ToolRequirementKind.NotPermitted, null, null, $"Il tool '{toolName}' non è nel catalogo dei permessi.");

        var risk = capability.Risk switch { CapabilityRisk.Low => "basso", CapabilityRisk.Medium => "medio", CapabilityRisk.High => "alto", _ => "critico" };
        return Classify(record, capability, trust) switch
        {
            PermissionOutcome.Denied => new ToolRequirement(ToolRequirementKind.NotPermitted, capability.Name, risk, $"La capability '{capability.Name}' non è consentita a questo agente."),
            PermissionOutcome.RequiresApproval => new ToolRequirement(ToolRequirementKind.NeedsApproval, capability.Name, risk, "Serve l'approvazione del CEO."),
            _ => new ToolRequirement(ToolRequirementKind.NoApprovalNeeded, capability.Name, risk, "Non serve l'approvazione."),
        };
    }

    /// <summary>L'esito dei permessi del manifest, inasprito da rischio critico e taint: l'unica definizione, usata da decisione e ispezione.</summary>
    private static PermissionOutcome Classify(AgentRecord agent, CapabilityDefinition capability, TrustLevel? trust)
    {
        var outcome = EvaluatePermissions(agent, capability);
        if (outcome != PermissionOutcome.Allowed)
            return outcome;
        if (capability.Risk == CapabilityRisk.Critical)
            return PermissionOutcome.RequiresApproval;
        // Un agente in PROVA è supervisato: nulla di rischio medio o più alto parte senza il ✅ del CEO, anche se il manifest lo consentirebbe. Finché non lo attiva (ORG-7).
        if (agent.State == AgentState.Probation && capability.Risk >= CapabilityRisk.Medium && !capability.Baseline)
            return PermissionOutcome.RequiresApproval;
        if (capability.Risk >= CapabilityRisk.High && trust == TrustLevel.ExternalSanitized)
            return PermissionOutcome.RequiresApproval; // taint: un'azione rischiosa su input esterni non parte senza il CEO
        return PermissionOutcome.Allowed;
    }

    private static PermissionOutcome EvaluatePermissions(AgentRecord agent, CapabilityDefinition capability)
    {
        var permissions = new PermissionSet(agent.Allowed, agent.RequiresApproval, agent.Denied);
        var outcome = permissions.Evaluate(capability.Name);
        if (outcome == PermissionOutcome.Denied && capability.Baseline && !ExplicitlyDenied(agent.Denied, capability.Name))
            return PermissionOutcome.Allowed; // le capability di base (notificare il CEO…) valgono salvo un divieto scritto apposta, non per il solo «*»
        return outcome;
    }

    private static bool ExplicitlyDenied(IReadOnlyList<string> denied, string capability) =>
        denied.Any(d => d != "*" && (d == capability || (d.EndsWith(".*", StringComparison.Ordinal) && capability.StartsWith(d[..^1], StringComparison.Ordinal))));

    private async ValueTask WriteAuditAsync(ToolCallRequest request, Verdict verdict, CancellationToken ct)
    {
        var session = _sessions.Resolve(request.SessionId);
        var raw = request.Input.ValueKind == JsonValueKind.Undefined ? "null" : request.Input.GetRawText();
        using var data = JsonDocument.Parse(BuildData(request, verdict, raw));

        await _audit.AppendAsync(new WorkforceAuditEvent(
            request.Identity.TenantId,
            "agent:" + request.Identity.AgentId,
            verdict.Allow ? AuditEventTypes.ToolAllowed : AuditEventTypes.ToolBlocked,
            "tool",
            request.ToolName,
            session?.TraceId,
            session?.SpanId,
            data.RootElement.Clone(),
            Outcome: verdict.Allow ? "allowed" : "denied"), ct).ConfigureAwait(false);

        if (verdict.ApprovalId is not null)
        {
            await _audit.AppendAsync(new WorkforceAuditEvent(
                request.Identity.TenantId, "system:policy", AuditEventTypes.ApprovalConsumed, "approval", verdict.ApprovalId,
                session?.TraceId, session?.SpanId, Outcome: "consumed"), ct).ConfigureAwait(false);
        }
    }

    private static string BuildData(ToolCallRequest request, Verdict verdict, string rawArguments)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteString("tool", request.ToolName);
            if (verdict.Capability is not null) w.WriteString("capability", verdict.Capability);
            w.WriteString("reason", verdict.Reason);
            if (verdict.Cause is not null) w.WriteString("cause", verdict.Cause);
            w.WriteString("argumentsHash", verdict.ArgumentsHash ?? ToolCallHasher.Hash(request.Input));
            w.WriteNumber("argumentsLength", rawArguments.Length);
            if (rawArguments.Length <= MaxLoggedArgumentChars)
            {
                w.WritePropertyName("arguments");
                using var doc = JsonDocument.Parse(rawArguments);
                doc.RootElement.WriteTo(w);
            }
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private sealed record Verdict(bool Allow, string Reason, string? Capability, string? Cause, string? ArgumentsHash, string? ApprovalId)
    {
        public static Verdict Deny(string reason, string? capability, string cause, string? argumentsHash = null) => new(false, reason, capability, cause, argumentsHash, null);

        public static Verdict Permit(string reason, string capability, string? argumentsHash = null, string? approvalId = null) => new(true, reason, capability, null, argumentsHash, approvalId);
    }
}
