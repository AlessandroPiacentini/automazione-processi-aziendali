using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Registry;
using Json.Schema;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Workforce.Orchestration;

/// <summary>Esito di un tool <c>geco-bus</c>: il testo va al modello.</summary>
/// <param name="Ok">Vero se il tool ha fatto ciò che doveva.</param>
/// <param name="Text">Risultato o motivo del rifiuto.</param>
public sealed record BusToolResult(bool Ok, string Text);

/// <summary>Generatore degli id del bus (<c>msg_</c>, <c>spn_</c>, <c>thr_</c>, <c>trc_</c>): prefisso + 128 bit casuali.</summary>
public static class Ids
{
    /// <summary>Un id nuovo con quel prefisso.</summary>
    public static string New(string prefix) => prefix + "_" + Guid.NewGuid().ToString("N");
}

/// <summary>Come è finito un task secondo l'agente (<c>complete_task</c> o <c>fail_task</c>).</summary>
/// <param name="Completed">Vero se completato.</param>
/// <param name="Summary">Esito o errore dichiarato.</param>
/// <param name="Recoverable">Per i fallimenti: se riprovare potrebbe riuscire.</param>
public sealed record TaskOutcome(bool Completed, string Summary, bool Recoverable = false);

/// <summary>Ricorda, per sessione, se l'agente ha chiuso il suo task: il Runner lo legge a fine turno.</summary>
public sealed class TaskOutcomeTracker
{
    private readonly ConcurrentDictionary<Guid, TaskOutcome> _outcomes = new();

    /// <summary>Registra l'esito (il primo vince: un task non si chiude due volte).</summary>
    public bool TryRecord(Guid sessionId, TaskOutcome outcome) => _outcomes.TryAdd(sessionId, outcome);

    /// <summary>Legge e toglie l'esito.</summary>
    public TaskOutcome? Take(Guid sessionId) => _outcomes.TryRemove(sessionId, out var o) ? o : null;
}

/// <summary>
/// Il lato control plane dei tool <c>geco-bus</c> (ADR-010). L'identità è <b>la sessione registrata per il token di turno</b>:
/// nessun argomento può cambiarla. Per ogni chiamata, in ordine: schema degli argomenti (lo stesso che vede il modello, chiuso) →
/// PolicyEngine (la tool call <c>mcp__geco-bus__&lt;nome&gt;</c> deve essere consentita, perché una chiamata HTTP diretta con il
/// token non passa dall'hook) → regole del bus (<see cref="IMessagePolicy"/>, dentro <see cref="IAgentBus.PublishAsync"/>).
/// Mittente, tenant, trace e trust dei messaggi sono sempre quelli della sessione.
/// </summary>
public sealed class BusToolService
{
    private static readonly TimeSpan DefaultAskExpiry = TimeSpan.FromHours(4);

    private static readonly TimeSpan MinAskExpiry = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan DefaultApprovalExpiry = TimeSpan.FromHours(2);
    private static readonly TimeSpan MaxExpiry = TimeSpan.FromDays(7);
    private const int MaxUrgentPerHour = 5;
    private const int MaxApprovalArgumentChars = 1500;
    private const int MaxOpenRequests = 5;

    private static readonly Dictionary<string, JsonSchema> Schemas = BusToolDefinitions.All.ToDictionary(
        t => t.Name, t => JsonSchema.FromText(t.InputSchema.GetRawText()), StringComparer.Ordinal);

    private readonly IPolicyEngine _policy;
    private readonly IToolRequirementInspector _inspector;
    private readonly IAgentBus _bus;
    private readonly IAgentRegistry _agents;
    private readonly IApprovalStore _approvals;
    private readonly TaskOutcomeTracker _outcomes;
    private readonly TimeProvider _time;
    private readonly ILogger<BusToolService>? _logger;
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _urgent = new(StringComparer.Ordinal);
    private readonly AgentLifecycle? _lifecycle;
    private readonly HiringDrafts? _drafts;
    private readonly CapabilityCatalog? _catalog;
    private readonly DevelopmentService? _development;
    private readonly OutboundService? _outbound;

    /// <summary>L'assunzione passa da un'approvazione del CEO consumata dal SERVIZIO (non dall'hook): ogni chiamata al bus è valutata due volte (hook e servizio) e un'approvazione è monouso.</summary>
    private const string HireTool = BusToolDefinitions.Prefix + "propose_hire";

    private const string HireCapability = "org.hire";

    /// <summary>Lo stesso schema per la creazione di un reparto dopo il kickoff: l'approvazione è del CEO e la consuma il servizio.</summary>
    private const string DepartmentTool = BusToolDefinitions.Prefix + "propose_department";

    private const string DepartmentCapability = "org.department";

    /// <summary>Un team intero (progetto non di sviluppo) è una serie di assunzioni con un'unica approvazione: stessa capability di <c>propose_hire</c>.</summary>
    private const string TeamTool = BusToolDefinitions.Prefix + "propose_team";

    /// <summary>Compone il servizio.</summary>
    public BusToolService(IPolicyEngine policy, IToolRequirementInspector inspector, IAgentBus bus, IAgentRegistry agents,
        IApprovalStore approvals, TaskOutcomeTracker outcomes, TimeProvider? time = null, ILogger<BusToolService>? logger = null,
        AgentLifecycle? lifecycle = null, HiringDrafts? drafts = null, CapabilityCatalog? catalog = null, DevelopmentService? development = null, OutboundService? outbound = null)
    {
        _development = development;
        _outbound = outbound;
        _lifecycle = lifecycle;
        _drafts = drafts;
        _catalog = catalog;
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _agents = agents ?? throw new ArgumentNullException(nameof(agents));
        _approvals = approvals ?? throw new ArgumentNullException(nameof(approvals));
        _outcomes = outcomes ?? throw new ArgumentNullException(nameof(outcomes));
        _time = time ?? TimeProvider.System;
        _logger = logger;
    }

    /// <summary>Esegue un tool per conto della sessione. Non lancia per un rifiuto: lo restituisce.</summary>
    public async ValueTask<BusToolResult> ExecuteAsync(AgentSession session, string tool, JsonElement args, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var definition = BusToolDefinitions.Find(tool ?? string.Empty);
        if (definition is null)
            return Fail("Tool sconosciuto.");

        var invalid = Validate(definition, args);
        if (invalid is not null)
            return Fail(invalid);

        ToolCallDecision decision;
        try
        {
            decision = await _policy.EvaluateToolCallAsync(new ToolCallRequest(session.Identity, session.SessionId, definition.QualifiedName, args, null), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogError(ex, "Errore del PolicyEngine su {Tool} per {Agent}", tool, session.Identity.AgentId);
            return Fail("Errore interno.");
        }
        if (decision.Verdict != ToolCallVerdict.Allow)
            return Fail(decision.Reason);

        try
        {
            return tool switch
            {
                "notify_user" => await NotifyAsync(session, args, ct).ConfigureAwait(false),
                "ask_user" => await AskAsync(session, args, ct).ConfigureAwait(false),
                "request_approval" => await RequestApprovalAsync(session, args, ct).ConfigureAwait(false),
                "get_pending" => await GetPendingAsync(session, ct).ConfigureAwait(false),
                "report_progress" => await ReportProgressAsync(session, args, ct).ConfigureAwait(false),
                "complete_task" => await CompleteAsync(session, args, ct).ConfigureAwait(false),
                "fail_task" => await FailTaskAsync(session, args, ct).ConfigureAwait(false),
                "escalate" => await EscalateAsync(session, args, ct).ConfigureAwait(false),
                "delegate_task" => await DelegateAsync(session, args, ct).ConfigureAwait(false),
                "send_to_agent" => await SendToAgentAsync(session, args, ct).ConfigureAwait(false),
                "get_org_info" => GetOrgInfo(session),
                "get_departments" => GetDepartments(),
                "hand_over" => await HandOverAsync(session, args, ct).ConfigureAwait(false),
                "preview_hire" => PreviewHire(session, args),
                "propose_hire" => await ProposeHireAsync(session, args, ct).ConfigureAwait(false),
                "preview_team" => await PreviewTeamAsync(session, args, ct).ConfigureAwait(false),
                "propose_team" => await ProposeTeamAsync(session, args, ct).ConfigureAwait(false),
                "preview_department" => PreviewDepartment(session, args),
                "propose_department" => await ProposeDepartmentAsync(session, args, ct).ConfigureAwait(false),
                "list_work_items" => await DevAsync(d => d.ListAsync(session, ct)).ConfigureAwait(false),
                "open_work_item" => await DevAsync(d => d.OpenAsync(session, args, ct)).ConfigureAwait(false),
                "record_verdict" => await DevAsync(d => d.VerdictAsync(session, args, ct)).ConfigureAwait(false),
                "run_verification" => await DevAsync(d => d.VerifyAsync(session, args, ct)).ConfigureAwait(false),
                "prepare_merge" => await DevAsync(d => d.PrepareMergeAsync(session, args, ct)).ConfigureAwait(false),
                "request_merge" => await RequestMergeAsync(session, args, ct).ConfigureAwait(false),
                "get_lead" => await OutAsync(o => o.GetLeadAsync(session, args, ct)).ConfigureAwait(false),
                "send_outbound" => await SendOutboundAsync(session, args, ct, book: false).ConfigureAwait(false),
                "book_call" => await SendOutboundAsync(session, args, ct, book: true).ConfigureAwait(false),
                _ => Fail("Tool sconosciuto."),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogError(ex, "Errore eseguendo {Tool} per {Agent}", tool, session.Identity.AgentId);
            return Fail("Errore interno: l'operazione non è stata eseguita.");
        }
    }

    // ───────────── i tool ─────────────

    private async ValueTask<BusToolResult> NotifyAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var priority = ParsePriority(Str(a, "priority")!);
        if (priority == NotificationPriority.Urgent && !TryTakeUrgentSlot(s.Identity))
            return Fail($"Troppe notifiche urgenti (massimo {MaxUrgentPerHour} all'ora per agente): usa priority normal.");

        var payload = Obj(("testo", Str(a, "text")), ("categoria", Str(a, "category")));
        var result = await PublishAsync(Message(s, MessageType.Notify, BusAddress.User, payload, priority), ct).ConfigureAwait(false);
        return result.Accepted ? Ok("Notifica accodata.") : Fail(result.Reason!);
    }

    private async ValueTask<BusToolResult> AskAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var parsedExpiry = ParseExpiry(Str(a, "scadenza"), DefaultAskExpiry, out var expiryError);
        if (parsedExpiry is not { } expiry)
            return Fail(expiryError!);
        if (expiry < MinAskExpiry)
            expiry = MinAskExpiry; // il CEO non sta davanti al telefono: una domanda che scade in un minuto non serve a nessuno
        if ((await _bus.ListOpenRequestsAsync(s.Identity.TenantId, ct).ConfigureAwait(false)).Count(r => r.From == BusAddress.Agent(s.Identity.AgentId)) >= MaxOpenRequests)
            return Fail($"Hai già {MaxOpenRequests} richieste aperte al CEO: aspetta le risposte prima di farne altre.");
        var onExpire = ParseOnExpire(Str(a, "on_expire"));
        if (onExpire == ExpiryAction.DefaultAction && string.IsNullOrWhiteSpace(Str(a, "default")))
            return Fail("on_expire=default_action richiede 'default'.");

        var thread = Ids.New("thr");
        var now = _time.GetUtcNow();
        var payload = new JsonObject
        {
            ["domanda"] = Str(a, "domanda"),
            ["thread"] = s.CorrelationId, // il filo del task: quando arriva la risposta il Runner riprende quella sessione
            ["opzioni"] = a.TryGetProperty("opzioni", out var o) ? JsonNode.Parse(o.GetRawText()) : new JsonArray(),
        };
        if (Str(a, "default") is { } d)
            payload["default"] = d;

        var message = Message(s, MessageType.Ask, BusAddress.User, ToElement(payload), NotificationPriority.Normal, correlation: thread, expiresAt: now + expiry, onExpire: onExpire);
        var result = await PublishAsync(message, ct).ConfigureAwait(false);
        return result.Accepted ? Ok($"Domanda inviata al CEO (correlationId {thread}). La risposta arriverà con get_pending.") : Fail(result.Reason!);
    }

    private async ValueTask<BusToolResult> RequestApprovalAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var tool = Str(a, "tool")!;
        var arguments = a.GetProperty("args");
        if (arguments.GetRawText().Length > MaxApprovalArgumentChars)
            return Fail($"Gli argomenti sono troppo lunghi per essere approvati (massimo {MaxApprovalArgumentChars} caratteri): il CEO deve poterli leggere per intero. Spezza l'azione in parti più piccole.");
        if ((await _bus.ListOpenRequestsAsync(s.Identity.TenantId, ct).ConfigureAwait(false)).Count(r => r.From == BusAddress.Agent(s.Identity.AgentId)) >= MaxOpenRequests)
            return Fail($"Hai già {MaxOpenRequests} richieste aperte al CEO: aspetta le risposte prima di farne altre.");
        if (tool == DevelopmentService.MergeTool && _development is not null && await _development.PrecheckMergeAsync(s, arguments, ct).ConfigureAwait(false) is { } refusal)
            return Fail(refusal);
        if (_outbound is not null && tool is OutboundService.SendTool or OutboundService.BookCallTool && await _outbound.PrecheckAsync(s, tool, arguments, ct).ConfigureAwait(false) is { } outboundRefusal)
            return Fail(outboundRefusal);
        var serviceCapability = tool == HireTool || tool == TeamTool ? HireCapability : tool == DepartmentTool ? DepartmentCapability : tool == DevelopmentService.MergeTool ? DevelopmentService.MergeCapability : OutboundService.GatedCapability(tool, arguments);
        var requirement = serviceCapability is not null ? HireRequirement(s, serviceCapability) : _inspector.Inspect(s.Identity, tool, arguments, s.Trust);
        switch (requirement.Kind)
        {
            case ToolRequirementKind.NotPermitted:
                return Fail($"Non puoi eseguire questa azione, quindi non ha senso chiedere l'approvazione: {requirement.Reason}");
            case ToolRequirementKind.NoApprovalNeeded:
                return Fail("Questa azione non richiede approvazione: eseguila direttamente.");
        }

        var parsedExpiry = ParseExpiry(Str(a, "scadenza"), DefaultApprovalExpiry, out var expiryError);
        if (parsedExpiry is not { } expiry)
            return Fail(expiryError!);

        var thread = Ids.New("thr");
        var now = _time.GetUtcNow();
        var hash = ToolCallHasher.Hash(arguments);
        await _approvals.CreateAsync(new ApprovalRecord(thread, s.Identity, requirement.Capability!, tool, hash, Str(a, "anteprima")!, s.TraceId, now, now + expiry), ct).ConfigureAwait(false);

        // Il CEO vede gli argomenti veri (quelli che verranno confrontati con l'hash), non solo l'anteprima scritta dall'agente.
        var payload = new JsonObject
        {
            ["capability"] = requirement.Capability,
            ["rischio"] = requirement.Risk,
            ["thread"] = s.CorrelationId,
            ["azione"] = new JsonObject { ["tool"] = tool, ["args"] = JsonNode.Parse(arguments.GetRawText()), ["argsHash"] = hash },
            ["anteprima"] = Str(a, "anteprima"),
        };
        var decision = new DecisionRecord(Str(a, "motivazione")!, Strings(a, "alternative_scartate"), s.TaskMessageId is null ? [] : [s.TaskMessageId]);
        var message = Message(s, MessageType.ApprovalRequest, BusAddress.User, ToElement(payload), NotificationPriority.Normal, decision: decision, correlation: thread, expiresAt: now + expiry, onExpire: ExpiryAction.Skip);
        var result = await PublishAsync(message, ct).ConfigureAwait(false);
        if (!result.Accepted)
        {
            await _approvals.MarkExpiredAsync(thread, now, ct).ConfigureAwait(false);
            return Fail(result.Reason!);
        }
        return Ok($"Richiesta inviata al CEO (correlationId {thread}). Non eseguire l'azione finché get_pending non riporta l'esito 'approvato'; poi esegui ESATTAMENTE gli stessi argomenti.");
    }

    private async ValueTask<BusToolResult> GetPendingAsync(AgentSession s, CancellationToken ct)
    {
        var replies = await _bus.TakeRepliesAsync(s.Identity, s.CorrelationId, ct).ConfigureAwait(false);
        if (replies.Count == 0)
            return Ok("Nessuna risposta in arrivo.");

        var items = new JsonArray();
        foreach (var r in replies)
        {
            var item = new JsonObject { ["tipo"] = r.Type switch { MessageType.Answer => "risposta", MessageType.ApprovalResult => "approvazione", _ => "evento" }, ["correlationId"] = r.CorrelationId };
            // Il contenuto di una risposta del CEO è testo: l'agente lo riceve come dato nel risultato del tool.
            if (r.Payload.ValueKind == JsonValueKind.Object)
                item["dettagli"] = JsonNode.Parse(r.Payload.GetRawText());
            items.Add(item);
        }
        return Ok(items.ToJsonString());
    }

    private async ValueTask<BusToolResult> ReportProgressAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var payload = new JsonObject { ["stato"] = Str(a, "stato") };
        if (a.TryGetProperty("percentuale", out var p)) payload["percentuale"] = p.GetInt32();
        if (Str(a, "prossimi_passi") is { } next) payload["prossimi_passi"] = next;
        var result = await PublishAsync(Message(s, MessageType.Progress, await RequesterAsync(s, ct).ConfigureAwait(false), ToElement(payload), NotificationPriority.Low), ct).ConfigureAwait(false);
        return result.Accepted ? Ok("Avanzamento registrato.") : Fail(result.Reason!);
    }

    /// <summary>Le richieste (domande e approvazioni) di questo agente ancora senza risposta nel thread della sessione.</summary>
    private async ValueTask<int> OpenRequestsOfAsync(AgentSession s, CancellationToken ct) =>
        (await _bus.ListOpenRequestsAsync(s.Identity.TenantId, ct).ConfigureAwait(false))
            .Count(r => r.From == BusAddress.Agent(s.Identity.AgentId)
                && (r.CorrelationId == s.CorrelationId || r.Payload.ValueKind == JsonValueKind.Object && r.Payload.TryGetProperty("thread", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == s.CorrelationId));

    private async ValueTask<BusToolResult> CompleteAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        // Con una domanda o un'approvazione ancora aperte il compito non è finito: chiuderlo farebbe perdere il filo (la sessione si dimentica) e la risposta del CEO arriverebbe a un agente senza contesto.
        if (await OpenRequestsOfAsync(s, ct).ConfigureAwait(false) > 0)
            return Fail("Hai una domanda o un'approvazione ancora aperta in questo compito: non chiuderlo con complete_task. Termina il turno senza chiamarlo: quando il CEO risponde riprendi da qui, con tutto il contesto.");
        // Un responsabile chiude il compito una volta sola, quando TUTTE le sue deleghe sono tornate: un esito per ogni consegna parziale riempirebbe di messaggi il CEO.
        var trace = await _bus.GetTraceAsync(s.TraceId, ct).ConfigureAwait(false);
        var me = BusAddress.Agent(s.Identity.AgentId);
        var delegated = trace.Count(m => m.Type == MessageType.Delegate && m.From == me && m.CorrelationId == s.CorrelationId);
        var returned = trace.Count(m => m.Type is MessageType.Complete or MessageType.Fail && m.To == me && m.CorrelationId == s.CorrelationId);
        if (delegated > returned)
            return Fail($"Hai ancora {delegated - returned} deleghe senza esito: non chiudere il compito. Termina il turno senza complete_task e senza scrivere al CEO: ti sveglio quando arrivano; chiudi con un solo esito di sintesi quando sono tornate tutte.");
        if (!_outcomes.TryRecord(s.SessionId, new TaskOutcome(true, Str(a, "esito")!)))
            return Fail("Il task è già stato chiuso.");

        var payload = new JsonObject
        {
            ["esito"] = Str(a, "esito"),
            ["artefatti"] = JsonSerializer.SerializeToNode(Strings(a, "artefatti")),
            ["verifiche"] = JsonSerializer.SerializeToNode(Strings(a, "verifiche")),
        };
        var decision = new DecisionRecord(Str(a, "motivazione")!, [], s.TaskMessageId is null ? [] : [s.TaskMessageId]);
        var result = await PublishAsync(Message(s, MessageType.Complete, await RequesterAsync(s, ct).ConfigureAwait(false), ToElement(payload), NotificationPriority.Normal, decision: decision), ct).ConfigureAwait(false);
        return result.Accepted ? Ok("Task chiuso. Puoi terminare.") : Fail(result.Reason!);
    }

    private async ValueTask<BusToolResult> FailTaskAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var recoverable = a.GetProperty("recuperabile").GetBoolean();
        if (!_outcomes.TryRecord(s.SessionId, new TaskOutcome(false, Str(a, "errore")!, recoverable)))
            return Fail("Il task è già stato chiuso.");

        var payload = new JsonObject { ["errore"] = Str(a, "errore"), ["recuperabile"] = recoverable };
        var result = await PublishAsync(Message(s, MessageType.Fail, await RequesterAsync(s, ct).ConfigureAwait(false), ToElement(payload), NotificationPriority.Normal), ct).ConfigureAwait(false);
        return result.Accepted ? Ok("Fallimento registrato. Puoi terminare.") : Fail(result.Reason!);
    }

    private async ValueTask<BusToolResult> EscalateAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var self = _agents.Find(s.Identity.TenantId, s.Identity.AgentId);
        if (self is null)
            return Fail("Agente non registrato.");
        var to = self.ReportsTo is null ? BusAddress.User : BusAddress.Agent(self.ReportsTo);
        var payload = new JsonObject { ["motivo"] = Str(a, "motivo"), ["cosa_serve"] = Str(a, "cosa_serve"), ["task_ref"] = s.TaskMessageId };
        var decision = new DecisionRecord(Str(a, "motivo")!, [], s.TaskMessageId is null ? [] : [s.TaskMessageId]);
        var result = await PublishAsync(Message(s, MessageType.Escalate, to, ToElement(payload), NotificationPriority.Normal, decision: decision), ct).ConfigureAwait(false);
        return result.Accepted ? Ok($"Escalation inviata a {to}.") : Fail(result.Reason!);
    }

    private async ValueTask<BusToolResult> DelegateAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var payload = new JsonObject { ["titolo"] = Str(a, "titolo"), ["descrizione"] = Str(a, "descrizione") };
        var decision = new DecisionRecord(Str(a, "motivazione")!, Strings(a, "alternative_scartate"), s.TaskMessageId is null ? [] : [s.TaskMessageId]);
        var result = await PublishAsync(Message(s, MessageType.Delegate, BusAddress.Agent(Str(a, "a")!), ToElement(payload), NotificationPriority.Normal, decision: decision, correlation: s.CorrelationId), ct).ConfigureAwait(false);
        return result.Accepted ? Ok("Compito delegato.") : Fail(result.Reason!);
    }

    private async ValueTask<BusToolResult> SendToAgentAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var result = await PublishAsync(Message(s, MessageType.Lateral, BusAddress.Agent(Str(a, "a")!), Obj(("testo", Str(a, "testo"))), NotificationPriority.Normal), ct).ConfigureAwait(false);
        return result.Accepted ? Ok("Messaggio inviato.") : Fail(result.Reason!);
    }

    // ───────────── organizzazione: assunzioni (ADR-016) ─────────────

    /// <summary>I tool critici che esegue il servizio stesso dopo aver consumato l'approvazione: il requisito è «la capability è fra quelle con approvazione del chiamante».</summary>
    private ToolRequirement HireRequirement(AgentSession s, string capability)
    {
        var record = _agents.Find(s.Identity.TenantId, s.Identity.AgentId);
        return record is not null && record.RequiresApproval.Contains(capability, StringComparer.Ordinal)
            ? new ToolRequirement(ToolRequirementKind.NeedsApproval, capability, "critico", "Serve l'approvazione del CEO.")
            : new ToolRequirement(ToolRequirementKind.NotPermitted, null, null, "Non sei autorizzato a questa azione.");
    }

    // ───────────── reparti di sviluppo (ADR-017) ─────────────

    private async ValueTask<BusToolResult> DevAsync(Func<DevelopmentService, Task<BusToolResult>> call) =>
        _development is null ? Fail("I reparti di sviluppo non sono attivi su questo nodo.") : await call(_development).ConfigureAwait(false);

    private async ValueTask<BusToolResult> OutAsync(Func<OutboundService, Task<BusToolResult>> call) =>
        _outbound is null ? Fail("Le azioni verso l'esterno non sono attive su questo nodo.") : await call(_outbound).ConfigureAwait(false);

    private async ValueTask<BusToolResult> SendOutboundAsync(AgentSession s, JsonElement a, CancellationToken ct, bool book)
    {
        if (_outbound is null)
            return Fail("Le azioni verso l'esterno non sono attive su questo nodo.");
        var (result, notify) = book ? await _outbound.BookCallAsync(s, a, ct).ConfigureAwait(false) : await _outbound.SendAsync(s, a, ct).ConfigureAwait(false);
        if (notify is not null)
            await PublishAsync(Message(s, MessageType.Notify, BusAddress.User, Obj(("testo", notify), ("categoria", "outcome")), NotificationPriority.Normal), ct).ConfigureAwait(false);
        return result;
    }

    private async ValueTask<BusToolResult> RequestMergeAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        if (_development is null)
            return Fail("I reparti di sviluppo non sono attivi su questo nodo.");
        var (result, notify) = await _development.MergeAsync(s, a, ct).ConfigureAwait(false);
        if (notify is not null)
            await PublishAsync(Message(s, MessageType.Notify, BusAddress.User, Obj(("testo", notify), ("categoria", "outcome")), NotificationPriority.Normal), ct).ConfigureAwait(false);
        return result;
    }

    private BusToolResult GetOrgInfo(AgentSession s)
    {
        if (_agents is not ManifestRegistry registry || _catalog is null)
            return Fail("L'organigramma non è disponibile.");
        var sb = new StringBuilder($"Organizzazione del tenant «{s.Identity.TenantId}» (solo il tuo tenant: ORG-8):");
        var all = registry.Manifests.Where(m => m.Tenant == s.Identity.TenantId).OrderBy(m => m.Id, StringComparer.Ordinal).ToList();
        foreach (var m in all)
        {
            var childrenBudget = all.Where(c => c.RiportaA == m.Id).Sum(c => c.Budget.TokenGiorno);
            sb.Append($"\n- {m.Id} [{m.Livello}, {m.Stato}] riporta a {m.RiportaA ?? "il CEO"}; budget {m.Budget.TokenGiorno:N0}/giorno" + (childrenBudget > 0 ? $" (già allocati ai riporti: {childrenBudget:N0})" : string.Empty)
                + $"; consentiti [{string.Join(", ", m.Permessi.Consentiti)}]; con approvazione [{string.Join(", ", m.Permessi.Approvazione)}]");
        }
        sb.Append("\n\nCapability assegnabili (rischio): " + string.Join(", ", _catalog.Capabilities.Where(c => c.Risk != CapabilityRisk.Critical).OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => $"{c.Name} ({c.Risk.ToString().ToLowerInvariant()})")));
        sb.Append("\nCritiche (solo con approvazione, mai fra i consentiti): " + string.Join(", ", _catalog.Capabilities.Where(c => c.Risk == CapabilityRisk.Critical).OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => c.Name)));
        sb.Append("\nRegole: i permessi del nuovo agente devono stare dentro quelli del suo responsabile (ORG-4); la somma dei budget dei riporti dentro quello del responsabile (ORG-5); nasce sempre in prova.");
        return Ok(sb.ToString());
    }

    private BusToolResult PreviewHire(AgentSession s, JsonElement a)
    {
        if (_lifecycle is null || _drafts is null)
            return Fail("Le assunzioni non sono attive su questo nodo.");
        var yaml = Str(a, "manifest")!;
        var (letter, errors) = _lifecycle.Preview(yaml);
        if (letter is null)
            return Fail("La proposta non è valida; correggila e riprova:\n- " + string.Join("\n- ", errors));
        if (letter.Tenant != s.Identity.TenantId)
            return Fail($"Puoi proporre assunzioni solo nel tuo tenant «{s.Identity.TenantId}» (ORG-8).");
        var id = _drafts.Save(letter.Tenant, yaml);
        return Ok($"Bozza {id} valida.\n\n{letter.Render()}\n\nPer assumere: request_approval con tool {HireTool}, args {{\"bozza\":\"{id}\"}} e come anteprima la lettera qui sopra; "
            + $"quando il CEO approva, chiama propose_hire con {{\"bozza\":\"{id}\"}}.");
    }

    private async ValueTask<BusToolResult> ProposeHireAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        if (_lifecycle is null || _drafts is null)
            return Fail("Le assunzioni non sono attive su questo nodo.");
        var record = _agents.Find(s.Identity.TenantId, s.Identity.AgentId);
        if (record is null || !record.RequiresApproval.Contains(HireCapability, StringComparer.Ordinal))
            return Fail("Non sei autorizzato a proporre assunzioni.");
        var yaml = _drafts.Get(s.Identity.TenantId, Str(a, "bozza")!);
        if (yaml is null)
            return Fail("Bozza sconosciuta o scaduta: rifai preview_hire.");

        // L'approvazione del CEO la consuma il servizio, qui, per ESATTAMENTE questa chiamata (stessi argomenti): senza, l'assunzione non parte.
        var approval = await _approvals.TryConsumeAsync(s.Identity, HireCapability, HireTool, ToolCallHasher.Hash(a), _time.GetUtcNow(), ct).ConfigureAwait(false);
        if (approval is null)
            return Fail("L'assunzione richiede l'approvazione del CEO: usa request_approval con questi stessi argomenti e riprova solo dopo l'esito.");

        var result = await _lifecycle.HireAsync(yaml, LifecycleActor.CeoApproved(approval.Id), ct).ConfigureAwait(false);
        if (!result.Ok)
            return Fail(result.Message);
        await PublishAsync(Message(s, MessageType.Notify, BusAddress.User, Obj(("testo", "✅ " + result.Message), ("categoria", "outcome")), NotificationPriority.Normal), ct).ConfigureAwait(false);
        return Ok(result.Message);
    }

    private async ValueTask<BusToolResult> PreviewTeamAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        if (_lifecycle is null || _drafts is null)
            return Fail("Le assunzioni non sono attive su questo nodo.");
        var yamls = a.GetProperty("manifests").EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToList();
        var (letters, errors) = await _lifecycle.PreviewTeamAsync(yamls, ct).ConfigureAwait(false);
        if (errors.Count > 0)
            return Fail("La proposta non è valida; correggila e riprova:\n- " + string.Join("\n- ", errors));
        if (letters.Any(l => l.Tenant != s.Identity.TenantId))
            return Fail($"Puoi proporre assunzioni solo nel tuo tenant «{s.Identity.TenantId}» (ORG-8).");
        var id = _drafts.Save(s.Identity.TenantId + "-team", JsonSerializer.Serialize(yamls));
        var rendered = string.Join("\n\n", letters.Select(l => l.Render()));
        return Ok($"Bozza {id} valida: {letters.Count} agenti.\n\n{rendered}\n\nPer assumerli tutti: request_approval con tool {TeamTool}, args {{\"bozza\":\"{id}\"}} e come anteprima le lettere qui sopra (una sintesi per agente); "
            + $"quando il CEO approva, chiama propose_team con {{\"bozza\":\"{id}\"}}.");
    }

    private async ValueTask<BusToolResult> ProposeTeamAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        if (_lifecycle is null || _drafts is null)
            return Fail("Le assunzioni non sono attive su questo nodo.");
        var record = _agents.Find(s.Identity.TenantId, s.Identity.AgentId);
        if (record is null || !record.RequiresApproval.Contains(HireCapability, StringComparer.Ordinal))
            return Fail("Non sei autorizzato a proporre assunzioni.");
        var json = _drafts.Get(s.Identity.TenantId + "-team", Str(a, "bozza")!);
        if (json is null)
            return Fail("Bozza sconosciuta o scaduta: rifai preview_team.");
        var approval = await _approvals.TryConsumeAsync(s.Identity, HireCapability, TeamTool, ToolCallHasher.Hash(a), _time.GetUtcNow(), ct).ConfigureAwait(false);
        if (approval is null)
            return Fail("L'assunzione del team richiede l'approvazione del CEO: usa request_approval con questi stessi argomenti e riprova solo dopo l'esito.");
        var result = await _lifecycle.HireTeamAsync(JsonSerializer.Deserialize<List<string>>(json) ?? [], LifecycleActor.CeoApproved(approval.Id), ct).ConfigureAwait(false);
        if (!result.Ok)
            return Fail(result.Message + (result.Errors.Count > 0 ? "\n- " + string.Join("\n- ", result.Errors.Take(6)) : string.Empty));
        await PublishAsync(Message(s, MessageType.Notify, BusAddress.User, Obj(("testo", "✅ " + result.Message), ("categoria", "outcome")), NotificationPriority.Normal), ct).ConfigureAwait(false);
        return Ok(result.Message);
    }

    private BusToolResult GetDepartments()
    {
        if (_lifecycle is null)
            return Ok("Non ci sono reparti di sviluppo su questo nodo.");
        var all = _lifecycle.Tenants.All();
        if (all.Count == 0)
            return Ok("Nessun reparto di sviluppo: nessun progetto è stato ancora aperto.");
        var sb = new StringBuilder("Reparti di sviluppo:");
        foreach (var t in all)
        {
            var repo = t.Repositories.Count > 0 ? $"{t.Repositories[0].Path} (ramo {t.Repositories[0].BaseBranch})" : "—";
            var status = t.Status switch { TenantStatus.Created => "creato, non ancora avviato", TenantStatus.Onboarding => "in onboarding (il CEO lo rende operativo con /reparto operativo)", _ => "operativo" };
            sb.Append($"\n- reparto:{t.Id} — {t.Nome}: {status}; {t.Developers} sviluppatori; repository {repo}; stack {t.Stack}");
        }
        return Ok(sb.ToString());
    }

    // Il direttore generale è la porta d'ingresso del CEO: capisce cosa serve e lo passa a chi se ne occupa. Il compito arriva come se lo avesse scritto il CEO (il committente resta lui:
    // domande e approvazioni vanno a lui), ma lo decide il codice qui: destinatario esistente e in servizio, mai la quarantena, un reparto solo se operativo.
    private async ValueTask<BusToolResult> HandOverAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var record = _agents.Find(s.Identity.TenantId, s.Identity.AgentId);
        if (record is null || !record.Allowed.Contains("bus.dispatch", StringComparer.Ordinal))
            return Fail("Non sei autorizzato a passare compiti.");
        var target = Str(a, "a")!;
        string tenant, agentId, label;
        if (target.StartsWith("reparto:", StringComparison.Ordinal))
        {
            var department = _lifecycle?.Tenants.Find(target["reparto:".Length..]);
            if (department is null)
                return Fail($"Reparto sconosciuto. Usa get_departments.");
            if (department.Status == TenantStatus.Created)
                return Fail($"Il reparto «{department.Nome}» è appena nato e non è stato avviato: l'onboarding lo avvia il CEO con /reparto avvia {department.Id}. Diglielo.");
            tenant = department.Id;
            agentId = department.Roles["pm"];
            label = $"il Project Manager del reparto «{department.Nome}»" + (department.Status == TenantStatus.Onboarding ? " (ancora in onboarding: può coordinare l'analisi del repository, ma non aprire lavori finché il CEO non lo rende operativo)" : string.Empty);
        }
        else
        {
            tenant = s.Identity.TenantId;
            if (target == s.Identity.AgentId || target == "staff.quarantena")
                return Fail("A questo agente non si passano compiti.");
            var destination = _agents.Find(tenant, target);
            if (destination is null || destination.State is not (AgentState.Active or AgentState.Probation))
                return Fail("Agente sconosciuto o non in servizio: guarda get_org_info.");
            agentId = target;
            label = target;
        }

        var message = new BusMessage(Ids.New("msg"), s.TraceId, Ids.New("spn"), s.SpanId, Ids.New("thr"), tenant, BusAddress.User, BusAddress.Agent(agentId), MessageType.Task, NotificationPriority.Normal,
            TrustLevel.Internal, Obj(("testo", Str(a, "testo")), ("origine", s.Identity.AgentId)), null, null, null, _time.GetUtcNow());
        var result = await PublishAsync(message, ct).ConfigureAwait(false);
        return result.Accepted ? Ok($"Passato a {label}: da qui parla direttamente con il CEO.") : Fail("Non è stato possibile passarlo: " + result.Reason);
    }

    // Il kickoff di un progetto: il CEO ha dato le specifiche a voce, l'agente le ha raccolte con le sue domande e ora le propone. Il codice valida, mostra TUTTO (percorso e comandi compresi) e crea
    // il reparto solo con il ✅ del CEO legato a questa bozza. Reparti solo interni (i clienti restano chiusi: ADR-017).
    private static string DraftKey(AgentSession s) => s.Identity.TenantId + "-reparto";

    private BusToolResult PreviewDepartment(AgentSession s, JsonElement a)
    {
        if (_lifecycle is null || _drafts is null)
            return Fail("La creazione di reparti non è attiva su questo nodo.");
        if (s.Identity.TenantId != "personale")
            return Fail("I reparti si creano solo dal tenant personale.");
        var id = Str(a, "id")!;
        var request = new System.Text.Json.Nodes.JsonObject
        {
            ["nome"] = Str(a, "nome"), ["tipo"] = "interno", ["isolamento"] = "nessuno", ["stack"] = Str(a, "stack"),
            ["repository"] = JsonSerializer.SerializeToNode(RepositoryOf(a.GetProperty("repository"))),
            ["regole_branch"] = Str(a, "regole_branch") ?? string.Empty,
            ["sviluppatori"] = a.TryGetProperty("sviluppatori", out var dv) && dv.TryGetInt32(out var devs) ? devs : 1,
            ["budget"] = a.TryGetProperty("budget", out var bv) && bv.TryGetInt64(out var budget) ? budget : 1_000_000,
            ["copertura_minima"] = a.TryGetProperty("copertura_minima", out var cv) && cv.TryGetInt32(out var cov) ? cov : 70,
        };
        var json = request.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        var (parameters, parseErrors) = DepartmentRequest.Parse(id, json);
        if (parameters is null)
            return Fail("La proposta non è valida:\n- " + string.Join("\n- ", parseErrors));
        var errors = _lifecycle.ValidateDepartment(parameters);
        if (errors.Count > 0)
            return Fail("La proposta non è valida; correggila (chiedendo al CEO ciò che manca) e riprova:\n- " + string.Join("\n- ", errors));

        var draft = _drafts.Save(DraftKey(s), id + "\n" + json);
        var repo = parameters.Repository;
        var summary = $"Nuovo reparto «{parameters.Name}» ({id})\nStack: {parameters.Stack}\nRepository «{repo.Id}»: {repo.Path} (ramo base {repo.BaseBranch})\n"
            + $"Build: {repo.BuildCommand ?? "—"}\nTest: {repo.TestCommand ?? "—"}\nAccettazione: {repo.AcceptanceCommand ?? "—"}\nCopertura: {repo.CoverageCommand ?? "—"} (minima {parameters.CoverageMinimum}% sulle righe modificate)\n"
            + $"Regole di branch: {(string.IsNullOrWhiteSpace(parameters.BranchRules) ? "—" : parameters.BranchRules)}\n"
            + $"Team: Project Manager, Tech Lead, Knowledge Keeper, Test Designer, Test Runner, Reviewer Sicurezza + {parameters.Developers} sviluppator{(parameters.Developers == 1 ? "e" : "i")} (tutti in prova)\n"
            + $"Budget: {parameters.DailyBudget:N0} token/giorno per l'intero reparto.";
        return Ok($"Bozza {draft} valida.\n\n{summary}\n\nPer crearlo: request_approval con tool {DepartmentTool}, args {{\"bozza\":\"{draft}\"}} e come anteprima il riepilogo qui sopra (così il CEO vede percorso e comandi esatti); "
            + $"quando il CEO approva, chiama propose_department con {{\"bozza\":\"{draft}\"}}.");
    }

    private static object RepositoryOf(JsonElement r) => new
    {
        id = Str(r, "id"), percorso = Str(r, "percorso"), ramo_base = Str(r, "ramo_base") ?? "main",
        build = Str(r, "build"), test = Str(r, "test"), accettazione = Str(r, "accettazione"), copertura = Str(r, "copertura"),
    };

    private async ValueTask<BusToolResult> ProposeDepartmentAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        if (_lifecycle is null || _drafts is null)
            return Fail("La creazione di reparti non è attiva su questo nodo.");
        var record = _agents.Find(s.Identity.TenantId, s.Identity.AgentId);
        if (record is null || !record.RequiresApproval.Contains(DepartmentCapability, StringComparer.Ordinal))
            return Fail("Non sei autorizzato a proporre reparti.");
        var json = _drafts.Get(DraftKey(s), Str(a, "bozza")!);
        if (json is null)
            return Fail("Bozza sconosciuta o scaduta: rifai preview_department.");

        var approval = await _approvals.TryConsumeAsync(s.Identity, DepartmentCapability, DepartmentTool, ToolCallHasher.Hash(a), _time.GetUtcNow(), ct).ConfigureAwait(false);
        if (approval is null)
            return Fail("La creazione del reparto richiede l'approvazione del CEO: usa request_approval con questi stessi argomenti e riprova solo dopo l'esito.");

        var cut = json.IndexOf((char)10);
        if (cut < 0)
            return Fail("Bozza non leggibile.");
        var id = json[..cut];
        var (parameters, _) = DepartmentRequest.Parse(id, json[(cut + 1)..]);
        if (parameters is null)
            return Fail("Bozza non leggibile.");
        var actor = LifecycleActor.CeoApproved(approval.Id);
        var created = await _lifecycle.CreateDepartmentAsync(parameters, actor, ct).ConfigureAwait(false);
        if (!created.Ok)
            return Fail(created.Message + (created.Errors.Count > 0 ? "\n- " + string.Join("\n- ", created.Errors.Take(6)) : string.Empty));
        var started = await _lifecycle.SetTenantStatusAsync(id, TenantStatus.Onboarding, actor, ct).ConfigureAwait(false);
        if (!started.Ok)
            return Fail(created.Message + " — ma l'avvio non è riuscito: " + started.Message);
        await DepartmentOnboarding.PublishAsync(_bus, _lifecycle, id, _time.GetUtcNow(), ct).ConfigureAwait(false);
        var text = $"✅ Il reparto «{parameters.Name}» è pronto, Sir: {parameters.Developers + 6} agenti in prova e onboarding già avviato.\nIl Project Manager le scriverà il report con le domande aperte. Quando è soddisfatto: /reparto operativo {id}";
        await PublishAsync(Message(s, MessageType.Notify, BusAddress.User, Obj(("testo", text), ("categoria", "outcome")), NotificationPriority.Normal), ct).ConfigureAwait(false);
        return Ok(text);
    }

    // ───────────── costruzione dei messaggi ─────────────

    private BusMessage Message(AgentSession s, MessageType type, BusAddress to, JsonElement payload, NotificationPriority priority,
        DecisionRecord? decision = null, string? correlation = null, DateTimeOffset? expiresAt = null, ExpiryAction? onExpire = null) =>
        new(Ids.New("msg"), s.TraceId, Ids.New("spn"), s.SpanId, correlation ?? s.CorrelationId, s.Identity.TenantId,
            BusAddress.Agent(s.Identity.AgentId), to, type, priority, s.Trust, payload, decision, expiresAt, onExpire, _time.GetUtcNow());

    private async ValueTask<BusAddress> RequesterAsync(AgentSession s, CancellationToken ct)
    {
        if (s.TaskMessageId is null)
            return BusAddress.User;
        var task = await _bus.GetAsync(s.TaskMessageId, ct).ConfigureAwait(false);
        // Un task del CEO, del Router o del sistema ha come committente chi lo ha mandato; un task delegato torna al delegante.
        return task is null || task.From.Kind is AddressKind.Router ? BusAddress.User : task.From;
    }

    private async ValueTask<PublishResult> PublishAsync(BusMessage message, CancellationToken ct) =>
        await _bus.PublishAsync(message, ct).ConfigureAwait(false);

    private bool TryTakeUrgentSlot(AgentIdentity agent)
    {
        var now = _time.GetUtcNow();
        var queue = _urgent.GetOrAdd(agent.TenantId + "/" + agent.AgentId, _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() > TimeSpan.FromHours(1))
                queue.Dequeue();
            if (queue.Count >= MaxUrgentPerHour)
                return false;
            queue.Enqueue(now);
            return true;
        }
    }

    // ───────────── argomenti ─────────────

    private static string? Validate(BusToolDefinition definition, JsonElement args)
    {
        if (args.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined))
            return "Gli argomenti devono essere un oggetto.";
        var node = args.ValueKind == JsonValueKind.Undefined ? new JsonObject() : JsonNode.Parse(args.GetRawText());
        var result = Schemas[definition.Name].Evaluate(node, new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (result.IsValid)
            return null;
        var errors = result.Details
            .Where(d => d.Errors is { Count: > 0 })
            .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}"))
            .Distinct(StringComparer.Ordinal)
            .Take(5);
        return "Argomenti non validi — " + string.Join("; ", errors);
    }

    private static string? Str(JsonElement a, string name) =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static List<string> Strings(JsonElement a, string name) =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : [];

    private static NotificationPriority ParsePriority(string text) => text switch { "low" => NotificationPriority.Low, "urgent" => NotificationPriority.Urgent, _ => NotificationPriority.Normal };

    private static ExpiryAction ParseOnExpire(string? text) => text switch { "default_action" => ExpiryAction.DefaultAction, "escalate" => ExpiryAction.Escalate, _ => ExpiryAction.Skip };

    private static TimeSpan? ParseExpiry(string? text, TimeSpan fallback, out string? error)
    {
        error = null;
        if (text is null)
            return fallback;
        var parsed = Registry.AgentManifest.ParseDuration(text);
        if (parsed is null || parsed > MaxExpiry)
        {
            error = "La scadenza va da 1 minuto a 7 giorni (es. 30m, 4h, 1d).";
            return null;
        }
        return parsed;
    }

    private static JsonElement Obj(params (string Key, string? Value)[] items)
    {
        var o = new JsonObject();
        foreach (var (k, v) in items)
            o[k] = v;
        return ToElement(o);
    }

    private static JsonElement ToElement(JsonNode node) => JsonSerializer.SerializeToElement(node);

    private static BusToolResult Ok(string text) => new(true, text);

    private static BusToolResult Fail(string text) => new(false, text);
}
