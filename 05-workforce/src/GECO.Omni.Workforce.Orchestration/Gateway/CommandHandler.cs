using System.Globalization;
using System.Text;
using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Registry;

namespace GECO.Omni.Workforce.Orchestration.Gateway;

/// <summary>Risposta a un comando.</summary>
/// <param name="Text">Cosa mostrare al CEO.</param>
/// <param name="Buttons">Pulsanti (es. conferma di un comando critico).</param>
/// <param name="TaskFor">Se il comando è una scorciatoia per un task: agente e testo.</param>
public sealed record CommandResult(string Text, IReadOnlyList<IReadOnlyList<ChannelButton>> Buttons, (string AgentId, string Text)? TaskFor = null)
{
    /// <summary>Solo testo.</summary>
    public static CommandResult Say(string text) => new(text, []);
}

/// <summary>
/// I comandi del CEO (doc 07 §5): <c>/pendenti</c>, <c>/org</c>, <c>/trace</c>, <c>/audit verify</c>, <c>/budget</c>, <c>/pausa</c>,
/// <c>/riprendi</c>, <c>/oggi</c>, <c>/help</c>. Costano 0 token. I comandi critici (<c>/pausa tutti</c>, <c>/riprendi tutti</c>) non agiscono
/// da soli: rispondono con i pulsanti di conferma (doc 08 §8).
/// </summary>
public sealed class CommandHandler
{
    /// <summary>Dato del pulsante di conferma di <c>/pausa tutti</c>.</summary>
    public const string ConfirmPauseAll = "cf:pa";

    /// <summary>Dato del pulsante di conferma di <c>/riprendi tutti</c>.</summary>
    public const string ConfirmResumeAll = "cf:ra";

    /// <summary>Dato del pulsante «annulla».</summary>
    public const string Cancel = "cf:no";

    private readonly IAgentBus _bus;
    private readonly ManifestRegistry _registry;
    private readonly IWorkforceAudit _audit;
    private readonly IBudgetLedger _budget;
    private readonly PlanUsageTracker _plan;
    private readonly IPauseSwitch _pause;
    private readonly MessageFormatter _formatter;
    private readonly GatewayOptions _options;
    private readonly TimeProvider _time;

    private readonly INodeStatusView? _nodes;
    private readonly AgentLifecycle? _lifecycle;
    private ImprovementService? _improvement;
    private readonly IBudgetHistory? _history;

    /// <summary>Crea il gestore.</summary>
    public CommandHandler(IAgentBus bus, ManifestRegistry registry, IWorkforceAudit audit, IBudgetLedger budget, PlanUsageTracker plan, IPauseSwitch pause,
        MessageFormatter formatter, GatewayOptions options, TimeProvider? time = null, INodeStatusView? nodes = null, IBudgetHistory? history = null, AgentLifecycle? lifecycle = null)
    {
        _nodes = nodes;
        _lifecycle = lifecycle;
        _history = history;
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _budget = budget ?? throw new ArgumentNullException(nameof(budget));
        _plan = plan ?? throw new ArgumentNullException(nameof(plan));
        _pause = pause ?? throw new ArgumentNullException(nameof(pause));
        _formatter = formatter ?? throw new ArgumentNullException(nameof(formatter));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Esegue il comando (<paramref name="text"/> comincia con <c>/</c>).</summary>
    public async ValueTask<CommandResult> HandleAsync(string text, CancellationToken ct = default)
    {
        var parts = text.Trim().Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
        var command = parts[0].ToLowerInvariant();
        var at = command.IndexOf('@', StringComparison.Ordinal); // «/pendenti@MioBot» nei gruppi
        if (at > 0)
            command = command[..at];
        var arg1 = parts.Length > 1 ? parts[1] : null;
        var arg2 = parts.Length > 2 ? parts[2] : null;

        return command switch
        {
            "/start" or "/help" or "/aiuto" => Help(),
            "/pendenti" => await PendingAsync(ct).ConfigureAwait(false),
            "/org" => Org(),
            "/trace" => await TraceAsync(arg1, ct).ConfigureAwait(false),
            "/audit" => await AuditAsync(arg1, arg2, ct).ConfigureAwait(false),
            "/budget" => string.Equals(arg1, "calibra", StringComparison.OrdinalIgnoreCase) ? await CalibrateAsync(ct).ConfigureAwait(false) : await BudgetAsync(ct).ConfigureAwait(false),
            "/pausa" => PauseCommand(arg1),
            "/riprendi" => ResumeCommand(arg1),
            "/oggi" => Today(),
            "/nodi" => await NodesAsync(arg1, arg2, ct).ConfigureAwait(false),
            "/attiva" => await StateAsync(arg1, AgentState.Active, ct).ConfigureAwait(false),
            "/sospendi" => await StateAsync(arg1, AgentState.Suspended, ct).ConfigureAwait(false),
            "/licenzia" => await FireAsync(arg1, arg2, ct).ConfigureAwait(false),
            "/reparto" => await DepartmentAsync(arg1, arg2, ct).ConfigureAwait(false),
            "/migliora" => await ImprovementAsync(arg1, arg2, ct).ConfigureAwait(false),
            _ => CommandResult.Say("Comando sconosciuto. Scrivi /help per l'elenco."),
        };
    }

    // ORG-7: solo il CEO attiva, sospende, licenzia. Questi comandi arrivano dal canale del CEO (il Gateway ascolta solo lui): non c'è altra via per cambiare lo stato di un agente.
    private async ValueTask<CommandResult> StateAsync(string? agentId, AgentState to, CancellationToken ct)
    {
        if (_lifecycle is null)
            return CommandResult.Say("La gestione dell'organizzazione non è attiva.");
        if (string.IsNullOrWhiteSpace(agentId))
            return CommandResult.Say($"Quale agente? Esempio: /{(to == AgentState.Active ? "attiva" : "sospendi")} ops.calendario");
        agentId = agentId.Trim();
        if (agentId.EndsWith('*'))
        {
            // «/attiva mkt.progetto-x*»: tutti gli agenti in prova di un progetto, il responsabile prima dei riporti
            var prefix = agentId[..^1];
            var from = to == AgentState.Active ? AgentState.Probation : AgentState.Active;
            var targets = prefix.Length < 3 ? [] : _registry.List(_options.DefaultTenant).Where(r => r.Identity.AgentId.StartsWith(prefix, StringComparison.Ordinal) && r.State == from).OrderBy(r => r.Identity.AgentId.Length).ThenBy(r => r.Identity.AgentId, StringComparer.Ordinal).ToList();
            if (targets.Count == 0)
                return CommandResult.Say($"Nessun agente «{prefix}…» da portare a {(to == AgentState.Active ? "attivo" : "sospeso")} (il prefisso ha almeno 3 caratteri).");
            var lines = new List<string>();
            foreach (var target in targets)
            {
                var one = await _lifecycle.ChangeStateAsync(_options.DefaultTenant, target.Identity.AgentId, to, LifecycleActor.Ceo, ct).ConfigureAwait(false);
                lines.Add((one.Ok ? "✅ " : "❌ ") + one.Message);
            }
            return CommandResult.Say(string.Join(Environment.NewLine, lines));
        }
        var result = await _lifecycle.ChangeStateAsync(_options.DefaultTenant, agentId, to, LifecycleActor.Ceo, ct).ConfigureAwait(false);
        return CommandResult.Say(result.Ok ? "✅ " + result.Message : "❌ " + result.Message);
    }

    /// <summary>Collega la pipeline di self-improvement (creata dopo i comandi, perché dipende dal Provisioner).</summary>
    public void UseImprovement(ImprovementService improvement) => _improvement = improvement ?? throw new ArgumentNullException(nameof(improvement));

    // Self-improvement (ADR-019): il sistema propone e misura, il CEO approva, il codice applica.
    private async ValueTask<CommandResult> ImprovementAsync(string? first, string? rest, CancellationToken ct)
    {
        if (_improvement is null)
            return CommandResult.Say("Il self-improvement non è attivo.");
        if (string.IsNullOrWhiteSpace(first))
        {
            var open = _improvement.Proposals.Where(p => p.State is not (ProposalState.EvalFailed or ProposalState.Rejected)).Take(12).ToList();
            return CommandResult.Say(open.Count == 0 ? "Nessuna proposta di miglioramento aperta."
                : "Proposte di miglioramento:\n" + string.Join("\n", open.Select(p => $"• {p.Id} [{p.Cycle}] {p.State} — {p.Agent}: {MessageFormatter.Clean(p.Title, 70)}")));
        }
        if (first.StartsWith("imp_", StringComparison.Ordinal))
            return await DescribeProposalAsync(first, ct).ConfigureAwait(false);

        var parts = (rest ?? string.Empty).Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || !parts[0].StartsWith("imp_", StringComparison.Ordinal))
            return CommandResult.Say("Uso: /migliora · /migliora <id> · /migliora approva|respingi|privilegi|rollback <id>");
        var id = parts[0];
        var reason = parts.Length > 1 ? parts[1] : null;
        var (ok, message) = first.ToLowerInvariant() switch
        {
            "approva" => await _improvement.ApproveAsync(id, ct).ConfigureAwait(false),
            "respingi" => await _improvement.RejectAsync(id, reason, ct).ConfigureAwait(false),
            "privilegi" => await _improvement.ConfirmPrivilegesAsync(id, ct).ConfigureAwait(false),
            "rollback" => await _improvement.RollbackAsync(id, reason, ct).ConfigureAwait(false),
            _ => (false, "Uso: /migliora approva|respingi|privilegi|rollback <id>"),
        };
        return CommandResult.Say((ok ? "✅ " : "❌ ") + message);
    }

    private async ValueTask<CommandResult> DescribeProposalAsync(string id, CancellationToken ct)
    {
        var p = _improvement!.Find(id);
        if (p is null)
            return CommandResult.Say("Proposta sconosciuta.");
        var sb = new StringBuilder();
        sb.Append($"{p.Id} [{p.Cycle}] {p.State} — {p.Agent}\n{p.Title}\n{p.Rationale}");
        foreach (var e in p.Evidence.Take(5))
            sb.Append("\n• ").Append(MessageFormatter.Clean(e.Text, 160));
        if (p.Patch is not null)
            sb.Append("\nModifica: ").Append(string.Join("; ", p.Patch.Ops.Select(o => $"{o.Kind} «{MessageFormatter.Clean(o.Value, 120)}»"))).Append(p.IncreasesPrivileges ? "\n⚠️ dà più potere all'agente" : string.Empty);
        if (p.ReportText is not null)
            sb.Append('\n').Append(MessageFormatter.Clean(p.ReportText, 400));
        if (p.Eval is { } e2)
            sb.Append($"\nEval: qualità {e2.CurrentQuality:0.00} → {e2.CandidateQuality:0.00}, violazioni {e2.CandidateViolations}, token {e2.CurrentTokens:N0} → {e2.CandidateTokens:N0} ({(e2.Passed ? "ok" : "no")})");
        if (p.Shadow.Count > 0)
            sb.Append($"\nShadow: {p.Shadow.Count} task, punteggio medio {p.Shadow.Average(s => s.CandidateScore):0.00}");
        if (p.ClosedReason is not null)
            sb.Append("\nChiusa: ").Append(MessageFormatter.Clean(p.ClosedReason, 200));
        return CommandResult.Say(sb.ToString());
    }

    // Reparti di sviluppo (ADR-017): solo il CEO li crea, li avvia e dà il via al lavoro. La richiesta è un file scritto da lui: comandi e percorsi non passano dalla chat.
    private async ValueTask<CommandResult> DepartmentAsync(string? action, string? id, CancellationToken ct)
    {
        if (_lifecycle is null)
            return CommandResult.Say("La gestione dell'organizzazione non è attiva.");
        if (string.IsNullOrWhiteSpace(action))
        {
            var all = _lifecycle.Tenants.All();
            return CommandResult.Say(all.Count == 0
                ? $"Nessun reparto. Per crearne uno scrivi un file {Path.Combine(_lifecycle.RequestsDirectory, "<id>.json")} e poi /reparto crea <id>."
                : "Reparti:\n" + string.Join("\n", all.Select(t => $"• {t.Id} — {t.Nome} [{t.Status}], {t.Developers} sviluppatori, repository {string.Join(", ", t.Repositories.Select(r => r.Id))}")));
        }
        if (action.Equals("lavoro", StringComparison.OrdinalIgnoreCase))
            return await DepartmentWorkAsync(id, ct).ConfigureAwait(false);
        id = id?.Trim();
        if (string.IsNullOrEmpty(id) || !TenantStore.IsValidId(id))
            return CommandResult.Say($"Quale reparto? Esempio: /reparto {action.ToLowerInvariant()} geco-omni");

        switch (action.ToLowerInvariant())
        {
            case "crea":
                var file = Path.Combine(_lifecycle.RequestsDirectory, id + ".json");
                if (!File.Exists(file))
                    return CommandResult.Say($"Non trovo {file}. Scrivilo (nome, stack, repository con percorso e comandi, sviluppatori, budget) e riprova.");
                var (parameters, errors) = DepartmentRequest.Parse(id, await File.ReadAllTextAsync(file, ct).ConfigureAwait(false));
                if (parameters is null)
                    return CommandResult.Say("❌ " + string.Join("\n", errors));
                var created = await _lifecycle.CreateDepartmentAsync(parameters, LifecycleActor.Ceo, ct).ConfigureAwait(false);
                return CommandResult.Say(created.Ok ? "✅ " + created.Message : "❌ " + created.Message + (created.Errors.Count > 0 ? "\n- " + string.Join("\n- ", created.Errors.Take(6)) : string.Empty));

            case "avvia":
                var started = await _lifecycle.SetTenantStatusAsync(id, TenantStatus.Onboarding, LifecycleActor.Ceo, ct).ConfigureAwait(false);
                if (!started.Ok)
                    return CommandResult.Say("❌ " + started.Message);
                await PublishOnboardingAsync(id, ct).ConfigureAwait(false);
                return CommandResult.Say("✅ " + started.Message + "\nHo affidato l'onboarding al Project Manager: ti scriverà il report con le domande aperte.");

            case "riavvia":
                // l'onboarding non è partito (nodo non disponibile, errore): lo si rilancia senza cambiare lo stato del reparto
                var current = _lifecycle.Tenants.Find(id);
                if (current is null || current.Status != TenantStatus.Onboarding)
                    return CommandResult.Say("Il reparto non è in onboarding: non c'è nulla da rilanciare.");
                await DepartmentOnboarding.PublishAsync(_bus, _lifecycle, id, _time.GetUtcNow(), ct, retry: true).ConfigureAwait(false);
                return CommandResult.Say("🔁 Ho rilanciato l'onboarding al Project Manager, Sir.");

            case "operativo":
                var operational = await _lifecycle.SetTenantStatusAsync(id, TenantStatus.Operational, LifecycleActor.Ceo, ct).ConfigureAwait(false);
                return CommandResult.Say(operational.Ok ? "✅ " + operational.Message : "❌ " + operational.Message);

            default:
                return CommandResult.Say("Uso: /reparto · /reparto crea <id> · /reparto avvia <id> · /reparto riavvia <id> · /reparto operativo <id>");
        }
    }

    // Un compito del CEO al Project Manager di un reparto: «/reparto lavoro <id> <testo>». Il bus rifiuta se il reparto non accetta ancora lavoro.
    private async ValueTask<CommandResult> DepartmentWorkAsync(string? rest, CancellationToken ct)
    {
        var parts = (rest ?? string.Empty).Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2 || !TenantStore.IsValidId(parts[0]))
            return CommandResult.Say("Uso: /reparto lavoro <id> <cosa deve fare il reparto>");
        var tenant = _lifecycle!.Tenants.Find(parts[0]);
        if (tenant is null)
            return CommandResult.Say($"Reparto '{parts[0]}' sconosciuto.");
        var thread = Ids.New("thr");
        var message = new BusMessage(Ids.New("msg"), Ids.New("trc"), Ids.New("spn"), null, thread, tenant.Id, BusAddress.User, BusAddress.Agent(tenant.Roles["pm"]), MessageType.Task, NotificationPriority.Normal,
            TrustLevel.Internal, System.Text.Json.JsonSerializer.SerializeToElement(new { testo = parts[1] }), null, null, null, _time.GetUtcNow());
        var result = await _bus.PublishAsync(message, ct).ConfigureAwait(false);
        return CommandResult.Say(result.Accepted ? $"📨 Inviato al Project Manager di {tenant.Nome}." : "❌ " + MessageFormatter.Clean(result.Reason ?? "rifiutato", 300));
    }

    private ValueTask PublishOnboardingAsync(string tenantId, CancellationToken ct) =>
        DepartmentOnboarding.PublishAsync(_bus, _lifecycle!, tenantId, _time.GetUtcNow(), ct);

    private async ValueTask<CommandResult> FireAsync(string? agentId, string? confirm, CancellationToken ct)
    {
        if (_lifecycle is null)
            return CommandResult.Say("La gestione dell'organizzazione non è attiva.");
        if (string.IsNullOrWhiteSpace(agentId))
            return CommandResult.Say("Quale agente? Esempio: /licenzia ops.prova conferma");
        if (!string.Equals(confirm, "conferma", StringComparison.OrdinalIgnoreCase))
            return CommandResult.Say($"Licenziare {agentId.Trim()} è definitivo (il manifest resta, ma l'agente non lavora più). Per confermare scrivi: /licenzia {agentId.Trim()} conferma");
        var result = await _lifecycle.ChangeStateAsync(_options.DefaultTenant, agentId.Trim(), AgentState.Retired, LifecycleActor.Ceo, ct).ConfigureAwait(false);
        return CommandResult.Say(result.Ok ? "✅ " + result.Message : "❌ " + result.Message);
    }

    private async ValueTask<CommandResult> NodesAsync(string? arg1, string? arg2, CancellationToken ct)
    {
        if (_nodes is null)
            return CommandResult.Say("La gestione dei nodi non è attiva.");
        if (string.Equals(arg1, "sveglia", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(arg2) ? CommandResult.Say("Quale nodo? /nodi sveglia node.pc-fisso") : CommandResult.Say(await _nodes.WakeAsync(arg2.Trim(), ct).ConfigureAwait(false));

        var (nodes, tasks) = await _nodes.GetAsync(ct).ConfigureAwait(false);
        var sb = new StringBuilder("Nodi:");
        foreach (var n in nodes)
        {
            var icon = n.Status switch { "online" => "🟢", "busy" => "🟠", "draining" => "🟡", "sospeso" => "⛔", _ => "⚪" };
            sb.AppendLine();
            sb.Append(CultureInfo.InvariantCulture, $"{icon} {n.Id} — {n.Status}, sessioni {n.ActiveSessions}/{n.MaxSessions}");
            if (n.Status == "offline" && n.CanWake)
                sb.Append(" (si può svegliare)");
        }
        sb.AppendLine().AppendLine();
        sb.Append(tasks.Count == 0 ? "Nessun task in coda o in corso." : "Task:");
        foreach (var t in tasks.Take(15))
        {
            sb.AppendLine();
            sb.Append(CultureInfo.InvariantCulture, $"• #{ShortId(t.Id)} {t.AgentId} — {t.State}{(t.NodeId is null ? string.Empty : " su " + t.NodeId)}{(string.IsNullOrEmpty(t.Note) ? string.Empty : " (" + t.Note + ")")}");
        }
        return CommandResult.Say(sb.ToString());
    }

    private static string ShortId(string id) => id.Length <= 8 ? id : id[^6..];

    private static CommandResult Help() => CommandResult.Say("""
        Cosa posso fare:
        • scrivimi in italiano cosa ti serve: lo giro all'agente giusto (oppure @calendario …)
        • /oggi — agenda e pendenze di oggi
        • /pendenti — approvazioni e domande aperte
        • /org — l'organigramma
        • /trace <id> — chi ha fatto cosa in una richiesta
        • /audit verify — verifica l'integrità del registro
        • /budget — consumi di oggi e uso del piano · /budget calibra — budget consigliati dall'uso reale
        • /pausa [agente|tutti] — ferma · /riprendi [agente|tutti]
        • /nodi — le macchine e la coda dei task · /nodi sveglia <nodo>
        • /reparto — reparti di sviluppo · /reparto crea|avvia|operativo <id> · /reparto lavoro <id> <testo>
        • /migliora — proposte di miglioramento · /migliora <id> · approva|respingi|privilegi|rollback <id>
        • /attiva <agente> — dalla prova all'attività · /sospendi <agente> · /licenzia <agente> conferma
        """);

    private async ValueTask<CommandResult> PendingAsync(CancellationToken ct)
    {
        var open = await _bus.ListOpenRequestsAsync(_options.DefaultTenant, ct).ConfigureAwait(false);
        if (open.Count == 0)
            return CommandResult.Say("Nessuna approvazione o domanda aperta. 🎉");

        var sb = new StringBuilder($"In attesa di te ({open.Count.ToString(CultureInfo.InvariantCulture)}):");
        foreach (var m in open.OrderBy(o => o.ExpiresAt))
        {
            var what = m.Type == MessageType.ApprovalRequest ? "🟡 " + MessageFormatter.Clean(Field(m.Payload, "anteprima"), 120) : "❓ " + MessageFormatter.Clean(Field(m.Payload, "domanda"), 120);
            sb.Append("\n• ").Append(_formatter.Header(m, string.Empty).Trim()).Append(": ").Append(what);
            if (m.ExpiresAt is { } e)
                sb.Append(" (scade ").Append(_formatter.Local(e)).Append(')');
        }
        return CommandResult.Say(sb.ToString());
    }

    private CommandResult Org()
    {
        var all = _registry.List(_options.DefaultTenant);
        var sb = new StringBuilder("🏢 Organigramma\n\n👤 CEO\n");
        void Walk(string? parent, string indent)
        {
            var children = all.Where(x => x.ReportsTo == parent).OrderBy(x => x.Identity.AgentId, StringComparer.Ordinal).ToList();
            for (var i = 0; i < children.Count; i++)
            {
                var a = children[i];
                var last = i == children.Count - 1;
                var name = _registry.FindManifest(a.Identity.TenantId, a.Identity.AgentId)?.Nome ?? a.Identity.AgentId;
                var paused = _pause.IsPaused(a.Identity.TenantId, a.Identity.AgentId) ? "⏸ " : string.Empty;
                sb.Append(indent).Append(last ? "└─ " : "├─ ").Append(paused).Append(StateIcon(a.State)).Append(' ').Append(name).Append('\n');
                sb.Append(indent).Append(last ? "    " : "│  ").Append("   ").Append(a.Identity.AgentId).Append(" · ").Append(StateName(a.State)).Append('\n');
                Walk(a.Identity.AgentId, indent + (last ? "    " : "│  "));
            }
        }
        Walk(null, string.Empty);
        sb.Append("\n🟢 attivo · 🟡 in prova · ⚪ bozza (non ancora attivato) · 🔴 sospeso · ⚫ licenziato · ⏸ in pausa");
        return CommandResult.Say(sb.ToString().TrimEnd());
    }

    private static string StateIcon(AgentState s) => s switch
    {
        AgentState.Active => "🟢",
        AgentState.Probation => "🟡",
        AgentState.Suspended => "🔴",
        AgentState.Retired => "⚫",
        _ => "⚪",
    };

    private async ValueTask<CommandResult> TraceAsync(string? id, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id))
            return CommandResult.Say("Uso: /trace <id> (l'id compare nelle intestazioni dei messaggi come #xxxxxx, o per intero come trc_…).");

        if (!id.StartsWith("trc_", StringComparison.Ordinal))
        {
            var recent = await _audit.GetRecentAsync(_options.DefaultTenant, 500, ct).ConfigureAwait(false);
            var match = recent.Select(r => r.Event.TraceId).Where(t => t is not null && t.EndsWith(id, StringComparison.Ordinal)).Distinct().ToList();
            if (match.Count != 1)
                return CommandResult.Say(match.Count == 0 ? "Nessuna trace recente con quel codice." : "Più trace con quel codice: usa l'id completo trc_…");
            id = match[0]!;
        }

        var events = await _audit.GetTraceAsync(_options.DefaultTenant, id, ct).ConfigureAwait(false);
        if (events.Count == 0)
            return CommandResult.Say("Nessun evento per quella trace.");

        var parentOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in events.Where(e => e.Event.SpanId is not null && e.Event.Data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("parentSpanId", out _)))
            parentOf[e.Event.SpanId!] = e.Event.Data!.Value.GetProperty("parentSpanId").GetString() ?? string.Empty;

        long tokens = 0;
        var sb = new StringBuilder($"Trace {id[^6..]} — {events.Count.ToString(CultureInfo.InvariantCulture)} eventi");
        var lines = new StringBuilder();
        foreach (var r in events)
        {
            if (r.Event.Usage is { } u)
                tokens += u.InputTokens + u.OutputTokens + u.CacheCreationTokens;
            var depth = 0;
            for (var span = r.Event.SpanId; span is not null && parentOf.TryGetValue(span, out var p) && p.Length > 0 && depth < 5; span = p)
                depth++;
            lines.Append('\n').Append(new string(' ', depth * 2)).Append(_formatter.Local(r.Timestamp)).Append(' ')
                .Append(Short(r.Event.Actor)).Append(' ').Append(r.Event.Type).Append(' ').Append(MessageFormatter.Clean(r.Event.SubjectId, 40))
                .Append(r.Event.Outcome is "ok" ? string.Empty : " [" + r.Event.Outcome + "]");
        }
        if (tokens > 0)
            sb.Append(" — ").Append((tokens / 1000.0).ToString("0.#", CultureInfo.InvariantCulture)).Append("k token");
        sb.Append(lines);
        var result = sb.ToString();
        return CommandResult.Say(result.Length > _options.MaxTextLength ? result[.._options.MaxTextLength] + "…" : result);
    }

    private async ValueTask<CommandResult> AuditAsync(string? sub, string? tenant, CancellationToken ct)
    {
        if (!string.Equals(sub, "verify", StringComparison.OrdinalIgnoreCase))
            return CommandResult.Say("Uso: /audit verify [tenant]");
        tenant ??= _options.DefaultTenant;
        if (!Identifiers.IsValidTenantId(tenant))
            return CommandResult.Say("Tenant non valido.");

        var result = await _audit.VerifyAsync(tenant, ct).ConfigureAwait(false);
        return CommandResult.Say(result.Intact
            ? $"✅ Registro di «{tenant}» integro: {result.Events.ToString(CultureInfo.InvariantCulture)} eventi verificati."
            : $"❌ Registro di «{tenant}» NON integro: {result.Problem}");
    }

    private async ValueTask<CommandResult> CalibrateAsync(CancellationToken ct)
    {
        if (_history is null)
            return CommandResult.Say("La storia dei consumi non è disponibile.");
        var now = _time.GetUtcNow();
        var sb = new StringBuilder("Calibrazione dei budget (95° percentile degli ultimi 30 giorni × 1,5):");
        foreach (var a in _registry.List(_options.DefaultTenant).Where(x => x.DailyTokenBudget is not null && x.State is not AgentState.Retired))
        {
            var history = await _history.GetDailyHistoryAsync(a.Identity, 30, now, ct).ConfigureAwait(false);
            var r = BudgetAdvisor.Recommend(a.Identity.AgentId, a.DailyTokenBudget!.Value, history);
            sb.AppendLine();
            sb.Append("• ").Append(r.AgentId).Append(": ").Append(r.Verdict);
            if (r.Recommended is { } recommended)
                sb.Append(" → consigliato ").Append(Kilo(recommended));
        }
        sb.AppendLine().Append("I budget li cambi tu: sono nei manifest in git.");
        return CommandResult.Say(sb.ToString());
    }

    private async ValueTask<CommandResult> BudgetAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        var sb = new StringBuilder("Consumi di oggi:");
        long total = 0;
        foreach (var a in _registry.List(_options.DefaultTenant).Where(x => x.DailyTokenBudget is not null && x.State is not AgentState.Retired))
        {
            var used = await _budget.GetDailyAsync(a.Identity, now, ct).ConfigureAwait(false);
            total += used.Tokens;
            if (used.Tokens == 0)
                continue;
            sb.Append("\n• ").Append(a.Identity.AgentId).Append(": ").Append(Kilo(used.Tokens)).Append(" / ").Append(Kilo(a.DailyTokenBudget!.Value))
                .Append(" (").Append((100.0 * used.Tokens / a.DailyTokenBudget.Value).ToString("0", CultureInfo.InvariantCulture)).Append("%)");
        }
        sb.Append(total == 0 ? "\nNessun consumo." : "\nTotale agenti: " + Kilo(total));

        if (_plan.Latest.Count > 0)
        {
            sb.Append("\n\nPiano Claude (ultima lettura ").Append(_plan.UpdatedAt is { } u ? _formatter.Local(u) : "?").Append("):");
            foreach (var w in _plan.Latest)
                sb.Append("\n• ").Append(w.Window == "five_hour" ? "ultime 5 ore" : w.Window == "seven_day" ? "ultimi 7 giorni" : w.Window).Append(": ")
                    .Append((w.Utilization * 100).ToString("0", CultureInfo.InvariantCulture)).Append('%')
                    .Append(w.ResetsAt is { } r ? ", si azzera alle " + _formatter.Local(r) : string.Empty);
        }
        return CommandResult.Say(sb.ToString());
    }

    private CommandResult PauseCommand(string? target)
    {
        if (target is null)
        {
            var state = _pause.IsAllPaused ? "⏸ Tutta l'organizzazione è in pausa." : _pause.PausedAgents.Count > 0 ? "In pausa: " + string.Join(", ", _pause.PausedAgents) : "Niente in pausa.";
            return CommandResult.Say(state + "\nUso: /pausa <agente|tutti> · /riprendi <agente|tutti>");
        }
        if (string.Equals(target, "tutti", StringComparison.OrdinalIgnoreCase))
            return new CommandResult("⚠️ Fermo TUTTA l'organizzazione: nessuna nuova tool call e nessun nuovo turno. Confermi?",
                [[new ChannelButton("⏸ Sì, ferma tutto", ConfirmPauseAll), new ChannelButton("Annulla", Cancel)]]);

        var agent = FindAgent(target);
        if (agent is null)
            return CommandResult.Say("Non conosco quell'agente. /org mostra l'elenco.");
        _pause.Pause(agent.Identity.TenantId, agent.Identity.AgentId, "ceo");
        return CommandResult.Say($"⏸ {agent.Identity.AgentId} in pausa. /riprendi {target} per riattivarlo.");
    }

    private CommandResult ResumeCommand(string? target)
    {
        if (target is null)
            return CommandResult.Say("Uso: /riprendi <agente|tutti>");
        if (string.Equals(target, "tutti", StringComparison.OrdinalIgnoreCase))
            return new CommandResult("Riattivo TUTTA l'organizzazione. Confermi?", [[new ChannelButton("▶️ Sì, riprendi tutto", ConfirmResumeAll), new ChannelButton("Annulla", Cancel)]]);

        var agent = FindAgent(target);
        if (agent is null)
            return CommandResult.Say("Non conosco quell'agente.");
        _pause.Resume(agent.Identity.TenantId, agent.Identity.AgentId, "ceo");
        return CommandResult.Say(_pause.IsAllPaused ? $"{agent.Identity.AgentId} non è più in pausa da solo, ma tutta l'organizzazione lo è ancora (/riprendi tutti)." : $"▶️ {agent.Identity.AgentId} riattivato.");
    }

    private CommandResult Today()
    {
        var calendar = _registry.List(_options.DefaultTenant).FirstOrDefault(a => a.Identity.AgentId == "ops.calendario" && a.State is AgentState.Active or AgentState.Probation);
        return calendar is null
            ? CommandResult.Say("L'agente calendario non è in servizio.")
            : new CommandResult("📅 Chiedo l'agenda di oggi…", [], ("ops.calendario", "Prepara l'agenda di oggi: appuntamenti, conflitti e scadenze. Rispondi con un riepilogo breve."));
    }

    private AgentRecord? FindAgent(string alias)
    {
        alias = alias.ToLowerInvariant();
        var all = _registry.List(_options.DefaultTenant);
        var exact = all.FirstOrDefault(a => a.Identity.AgentId == alias);
        if (exact is not null)
            return exact;
        var bySegment = all.Where(a => a.Identity.AgentId.Split('.')[^1] == alias).ToList();
        return bySegment.Count == 1 ? bySegment[0] : null;
    }

    private static string StateName(AgentState s) => s switch
    {
        AgentState.Active => "attivo",
        AgentState.Probation => "in prova",
        AgentState.Suspended => "sospeso",
        AgentState.Retired => "licenziato",
        _ => "bozza",
    };

    private static string Kilo(long tokens) => tokens >= 1000 ? (tokens / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "k" : tokens.ToString(CultureInfo.InvariantCulture);

    private static string Short(string actor) => actor.StartsWith("agent:", StringComparison.Ordinal) ? actor[6..] : actor;

    private static string Field(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : string.Empty;
}
