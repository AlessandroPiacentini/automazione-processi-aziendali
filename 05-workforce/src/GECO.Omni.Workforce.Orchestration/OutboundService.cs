using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GECO.Omni.Workforce.Domain;

namespace GECO.Omni.Workforce.Orchestration;

/// <summary>Limiti delle azioni in uscita (decisi dal CEO, mai dagli agenti).</summary>
public sealed class OutboundOptions
{
    /// <summary>Messaggi in uscita al giorno per agente.</summary>
    public int MaxPerAgentPerDay { get; set; } = 30;

    /// <summary>Domini ammessi nei link dei messaggi (vuoto = nessun link ammesso).</summary>
    public List<string> AllowedDomains { get; set; } = [];

    /// <summary>Piattaforme su cui si può pubblicare.</summary>
    public List<string> Platforms { get; set; } = ["instagram", "tiktok", "youtube"];

    /// <summary>Quanto in anticipo, al minimo, si può fissare una call.</summary>
    public TimeSpan MinCallLead { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Quanto in avanti, al massimo, si può fissare una call.</summary>
    public TimeSpan MaxCallLead { get; set; } = TimeSpan.FromDays(60);
}

/// <summary>
/// Tutto ciò che esce dal sistema verso terzi passa da qui (doc 08, T6): l'agente indica <i>cosa</i> dire e a <i>quale riferimento</i>; il destinatario vero (numero, id del commento) lo risolve
/// il codice da una allowlist (CRM, riferimenti raccolti); il messaggio parte solo con l'approvazione del CEO su quel testo esatto, consumata dal servizio, e dopo controlli di contenuto
/// (link, elenchi di contatti, segreti, consenso, limite giornaliero).
/// </summary>
public sealed class OutboundService
{
    /// <summary>I tool gestiti qui.</summary>
    public const string SendTool = BusToolDefinitions.Prefix + "send_outbound";

    /// <summary>Il tool che fissa una call.</summary>
    public const string BookCallTool = BusToolDefinitions.Prefix + "book_call";

    private static readonly Regex Url = new(@"(?i)\b(?:https?://|www\.)[^\s<>""']+|\b[a-z0-9-]+\.(?:com|net|org|it|io|me|ly|app|link|xyz|ru|cn|info)\b[^\s]*", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex Email = new(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex Phone = new(@"(?<!\d)\+?\d[\d\s().-]{7,}\d(?!\d)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private readonly ICrmClient _crm;
    private readonly IWhatsAppSender _whatsapp;
    private readonly ISocialPublisher _social;
    private readonly IReferenceStore _references;
    private readonly IApprovalStore _approvals;
    private readonly IAgentRegistry _agents;
    private readonly IAgentBus _bus;
    private readonly IWorkforceAudit _audit;
    private readonly IAuditQuery? _auditQuery;
    private readonly OutboundOptions _options;
    private readonly TimeProvider _time;

    /// <summary>Compone il servizio.</summary>
    public OutboundService(ICrmClient crm, IWhatsAppSender whatsapp, ISocialPublisher social, IReferenceStore references, IApprovalStore approvals, IAgentRegistry agents, IAgentBus bus,
        IWorkforceAudit audit, OutboundOptions? options = null, TimeProvider? time = null, IAuditQuery? auditQuery = null)
    {
        _crm = crm ?? throw new ArgumentNullException(nameof(crm));
        _whatsapp = whatsapp ?? throw new ArgumentNullException(nameof(whatsapp));
        _social = social ?? throw new ArgumentNullException(nameof(social));
        _references = references ?? throw new ArgumentNullException(nameof(references));
        _approvals = approvals ?? throw new ArgumentNullException(nameof(approvals));
        _agents = agents ?? throw new ArgumentNullException(nameof(agents));
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _auditQuery = auditQuery;
        _options = options ?? new OutboundOptions();
        _time = time ?? TimeProvider.System;
    }

    /// <summary>La capability di un canale.</summary>
    public static string? CapabilityFor(string? channel) => channel switch
    {
        "whatsapp" => "outbound.whatsapp",
        "social_reply" => "outbound.social_reply",
        "social_post" => "outbound.social_post",
        _ => null,
    };

    /// <summary>La capability con approvazione di un tool gestito qui, dato l'argomento.</summary>
    public static string? GatedCapability(string tool, JsonElement args) => tool switch
    {
        SendTool => CapabilityFor(Str(args, "canale")),
        BookCallTool => "sales.book_call",
        _ => null,
    };

    /// <summary>Legge la scheda strutturata di un lead (senza telefono né testo libero).</summary>
    public async Task<BusToolResult> GetLeadAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var lead = await _crm.GetLeadAsync(s.Identity.TenantId, Str(a, "lead_id")!, ct).ConfigureAwait(false);
        return lead is null
            ? Fail("Lead sconosciuto.")
            : Ok($"Lead {lead.Id}: {Clean(lead.Name)}, fase {lead.Stage}, fonte {Clean(lead.Source)}, consenso WhatsApp {(lead.Consent ? "sì" : "no")}, entrato il {lead.CreatedAt:yyyy-MM-dd}.");
    }

    /// <summary>Controlli prima di chiedere l'approvazione al CEO: non gli si propone un invio che il codice rifiuterebbe.</summary>
    /// <returns>Il motivo del rifiuto, o null.</returns>
    public async Task<string?> PrecheckAsync(AgentSession s, string tool, JsonElement args, CancellationToken ct)
    {
        if (tool == BookCallTool)
            return (await ResolveCallAsync(s, args, ct).ConfigureAwait(false)).Error;
        var resolved = await ResolveAsync(s, args, ct).ConfigureAwait(false);
        return resolved.Error;
    }

    /// <summary>Invia il messaggio approvato.</summary>
    public async Task<(BusToolResult Result, string? Notify)> SendAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var resolved = await ResolveAsync(s, a, ct).ConfigureAwait(false);
        if (resolved.Error is not null)
            return (Fail(resolved.Error), null);

        var capability = CapabilityFor(Str(a, "canale"))!;
        var record = _agents.Find(s.Identity.TenantId, s.Identity.AgentId);
        if (record is null || !record.RequiresApproval.Contains(capability, StringComparer.Ordinal))
            return (Fail("Non sei autorizzato a questo canale."), null);

        var approval = await _approvals.TryConsumeAsync(s.Identity, capability, SendTool, ToolCallHasher.Hash(a), _time.GetUtcNow(), ct).ConfigureAwait(false);
        if (approval is null)
        {
            await AuditAsync(s, "outbound.refused", Str(a, "canale")!, new { motivo = "nessuna approvazione" }, "denied", ct).ConfigureAwait(false);
            return (Fail("L'invio richiede l'approvazione del CEO su questo testo esatto: usa request_approval con questi stessi argomenti e riprova solo dopo l'esito."), null);
        }

        var text = Str(a, "testo")!;
        try
        {
            switch (Str(a, "canale"))
            {
                case "whatsapp":
                    await _whatsapp.SendTextAsync(resolved.Target!, text, ct).ConfigureAwait(false);
                    break;
                case "social_reply":
                    await _social.ReplyAsync(resolved.Platform!, resolved.Target!, text, ct).ConfigureAwait(false);
                    break;
                default:
                    await _social.PostAsync(resolved.Platform!, text, ct).ConfigureAwait(false);
                    break;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or TimeoutException)
        {
            await AuditAsync(s, "outbound.failed", Str(a, "canale")!, new { riferimento = Str(a, "riferimento"), errore = ex.GetType().Name, approvazione = approval.Id }, "failed", ct).ConfigureAwait(false);
            return (Fail("Invio non riuscito: " + ex.Message), $"⚠️ Invio non riuscito ({Str(a, "canale")}): {ex.Message}");
        }

        await AuditAsync(s, "outbound.sent", Str(a, "canale")!, new { riferimento = Str(a, "riferimento"), testo = SecretRedactor.Redact(text), approvazione = approval.Id }, "ok", ct).ConfigureAwait(false);
        return (Ok("Inviato."), null);
    }

    /// <summary>Fissa la call approvata: CRM aggiornato e compito all'agenda.</summary>
    public async Task<(BusToolResult Result, string? Notify)> BookCallAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var resolved = await ResolveCallAsync(s, a, ct).ConfigureAwait(false);
        if (resolved.Error is not null)
            return (Fail(resolved.Error), null);
        var record = _agents.Find(s.Identity.TenantId, s.Identity.AgentId);
        if (record is null || !record.RequiresApproval.Contains("sales.book_call", StringComparer.Ordinal))
            return (Fail("Non sei autorizzato a fissare call."), null);

        var approval = await _approvals.TryConsumeAsync(s.Identity, "sales.book_call", BookCallTool, ToolCallHasher.Hash(a), _time.GetUtcNow(), ct).ConfigureAwait(false);
        if (approval is null)
            return (Fail("La call richiede l'approvazione del CEO: usa request_approval con questi stessi argomenti e riprova solo dopo l'esito."), null);

        var lead = resolved.Lead!;
        var when = resolved.When;
        await _crm.UpdateLeadAsync(s.Identity.TenantId, lead.Id, "call_fissata", $"Call il {when:yyyy-MM-dd HH:mm} (fissata da {s.Identity.AgentId}). {Clean(Str(a, "nota") ?? string.Empty)}".Trim(), ct).ConfigureAwait(false);
        await AuditAsync(s, "sales.call_booked", lead.Id, new { quando = when, approvazione = approval.Id }, "ok", ct).ConfigureAwait(false);

        // L'evento in agenda lo crea l'agente del calendario, con le sue regole (evento personale: senza invitati).
        if (_agents.Find(s.Identity.TenantId, "ops.calendario") is not null)
        {
            var id = $"call_{lead.Id}_{when.UtcDateTime:yyyyMMddHHmm}";
            var task = new BusMessage(id, id, Ids.New("spn"), null, id, s.Identity.TenantId, BusAddress.User, BusAddress.Agent("ops.calendario"), MessageType.Task, NotificationPriority.Normal, TrustLevel.Internal,
                JsonSerializer.SerializeToElement(new { testo = $"Crea nel calendario un evento personale «Call con {Clean(lead.Name)}» il {when.ToString("yyyy-MM-dd 'alle' HH:mm", CultureInfo.InvariantCulture)} ({when:zzz}), durata 30 minuti, senza invitati.", origine = "sales.book_call" }),
                null, null, null, _time.GetUtcNow());
            await _bus.PublishAsync(task, ct).ConfigureAwait(false);
        }
        return (Ok($"Call fissata con {Clean(lead.Name)} il {when:yyyy-MM-dd HH:mm}."), $"📞 Call fissata con {Clean(lead.Name)} il {when:dd/MM/yyyy HH:mm}.");
    }

    private sealed record Resolution(string? Error, string? Target = null, string? Platform = null);

    private async Task<Resolution> ResolveAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var channel = Str(a, "canale");
        var reference = Str(a, "riferimento");
        var text = Str(a, "testo");
        if (CapabilityFor(channel) is null || reference is null || text is null)
            return new Resolution("Richiesta non valida.");
        var tenant = s.Identity.TenantId;

        var guard = CheckContent(text);
        if (guard is not null)
            return new Resolution(guard);

        Resolution target;
        switch (channel)
        {
            case "whatsapp":
                var lead = await _crm.GetLeadAsync(tenant, reference, ct).ConfigureAwait(false);
                if (lead is null)
                    return new Resolution("Il destinatario non è un lead del CRM: non si scrive a numeri che il sistema non conosce.");
                if (!lead.Consent)
                    return new Resolution("Il lead non ha dato il consenso a essere contattato su WhatsApp.");
                if (string.IsNullOrWhiteSpace(lead.Phone))
                    return new Resolution("Il lead non ha un numero di telefono nel CRM.");
                if (lead.Stage is "perso")
                    return new Resolution("Il lead è chiuso come perso.");
                target = new Resolution(null, lead.Phone);
                break;
            case "social_reply":
                var collected = await _references.FindAsync(tenant, reference, ct).ConfigureAwait(false);
                if (collected is not { Kind: "social" })
                    return new Resolution("Il riferimento non è un commento o messaggio che il sistema ha raccolto per te.");
                if (collected.Agent != s.Identity.AgentId)
                    return new Resolution("Quel riferimento è stato consegnato a un altro agente.");
                target = new Resolution(null, collected.Target, collected.Platform);
                break;
            default:
                if (!_options.Platforms.Contains(reference, StringComparer.OrdinalIgnoreCase))
                    return new Resolution($"Piattaforma non ammessa: {Clean(reference)}.");
                target = new Resolution(null, reference, reference.ToLowerInvariant());
                break;
        }

        var sent = await SentTodayAsync(s, ct).ConfigureAwait(false);
        return sent >= _options.MaxPerAgentPerDay ? new Resolution($"Hai raggiunto il limite di {_options.MaxPerAgentPerDay} invii al giorno.") : target;
    }

    private sealed record CallResolution(string? Error, Lead? Lead = null, DateTimeOffset When = default);

    private async Task<CallResolution> ResolveCallAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var lead = await _crm.GetLeadAsync(s.Identity.TenantId, Str(a, "lead_id") ?? string.Empty, ct).ConfigureAwait(false);
        if (lead is null)
            return new CallResolution("Lead sconosciuto.");
        if (lead.Stage is not ("nuovo" or "in_setting"))
            return new CallResolution($"Il lead è in fase «{lead.Stage}»: non si fissa una call.");
        if (!DateTimeOffset.TryParse(Str(a, "quando"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
            return new CallResolution("Data e ora non valide.");
        var now = _time.GetUtcNow();
        if (when < now + _options.MinCallLead || when > now + _options.MaxCallLead)
            return new CallResolution("La call deve essere fra almeno un'ora e non oltre 60 giorni.");
        return new CallResolution(null, lead, when);
    }

    /// <summary>I controlli sul testo: link, elenchi di contatti, segreti.</summary>
    private string? CheckContent(string text)
    {
        foreach (Match m in Url.Matches(text))
        {
            var host = HostOf(m.Value);
            if (!_options.AllowedDomains.Any(d => host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase)))
                return $"Il messaggio contiene un link a «{Clean(host)}», che non è fra i domini ammessi.";
        }
        if (Email.Matches(text).Count + Phone.Matches(text).Count >= 2)
            return "Il messaggio contiene più indirizzi o numeri: sembra un elenco di contatti e non si invia.";
        if (SecretRedactor.Redact(text) != text)
            return "Il messaggio contiene qualcosa che sembra un segreto o un dato sensibile.";
        return null;
    }

    private static string HostOf(string url)
    {
        var s = Regex.Replace(url, "^[a-z]+://", string.Empty, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var end = s.IndexOfAny(['/', '?', '#', ':']);
        return (end < 0 ? s : s[..end]).TrimEnd('.', ',', ';', ')');
    }

    private async Task<int> SentTodayAsync(AgentSession s, CancellationToken ct)
    {
        if (_auditQuery is null)
            return 0;
        var now = _time.GetUtcNow();
        var events = await _auditQuery.GetRangeAsync(s.Identity.TenantId, now - TimeSpan.FromHours(24), now.AddMinutes(1), ct).ConfigureAwait(false);
        return events.Count(e => e.Event.Type == "outbound.sent" && e.Event.Actor == "agent:" + s.Identity.AgentId);
    }

    private async Task AuditAsync(AgentSession s, string type, string subject, object data, string outcome, CancellationToken ct) =>
        await _audit.AppendAsync(new WorkforceAuditEvent(s.Identity.TenantId, "agent:" + s.Identity.AgentId, type, "outbound", subject, s.TraceId, s.SpanId, JsonSerializer.SerializeToElement(data), null, null, outcome), ct).ConfigureAwait(false);

    private static string Clean(string text) => QuarantineService.Clean(text, 120);

    private static string? Str(JsonElement a, string name) =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static BusToolResult Ok(string text) => new(true, text);

    private static BusToolResult Fail(string text) => new(false, text);
}

/// <summary>
/// La pipeline dei collector (codice, non agenti): prende un contenuto esterno grezzo, lo fa leggere dalla quarantena, registra il destinatario vero nel registro dei riferimenti e consegna
/// all'agente <b>solo</b> il dato ripulito, con trust «esterno»: il testo grezzo non esce mai da qui.
/// </summary>
public sealed class ExternalEventPipeline
{
    private readonly QuarantineService _quarantine;
    private readonly IAgentBus _bus;
    private readonly IReferenceStore _references;
    private readonly IAgentRegistry _agents;
    private readonly TimeProvider _time;

    /// <summary>Compone la pipeline.</summary>
    public ExternalEventPipeline(QuarantineService quarantine, IAgentBus bus, IReferenceStore references, IAgentRegistry agents, TimeProvider? time = null)
    {
        _quarantine = quarantine ?? throw new ArgumentNullException(nameof(quarantine));
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _references = references ?? throw new ArgumentNullException(nameof(references));
        _agents = agents ?? throw new ArgumentNullException(nameof(agents));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Un evento esterno da consegnare.</summary>
    /// <param name="Tenant">Il tenant.</param>
    /// <param name="Collector">Il collector (<c>collector.whatsapp</c>…).</param>
    /// <param name="Kind">Il tipo per la quarantena.</param>
    /// <param name="ExternalId">L'id sulla piattaforma d'origine (per non consegnare due volte lo stesso evento).</param>
    /// <param name="Raw">Il testo grezzo.</param>
    /// <param name="TargetAgent">L'agente a cui va.</param>
    /// <param name="Reference">Il riferimento di risposta: l'id del lead (WhatsApp) o <c>null</c>.</param>
    /// <param name="SocialPlatform">Per i social: la piattaforma; il destinatario vero è <paramref name="ExternalId"/>.</param>
    public sealed record Event(string Tenant, string Collector, string Kind, string ExternalId, string Raw, string TargetAgent, string? Reference = null, string? SocialPlatform = null);

    /// <summary>Consegna l'evento. Restituisce l'id del messaggio, o il motivo per cui non è stato consegnato.</summary>
    public async Task<(string? MessageId, string? Reason)> IngestAsync(Event e, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(e);
        var target = _agents.Find(e.Tenant, e.TargetAgent);
        if (target is null || !target.ExternalInputs)
            return (null, $"'{e.TargetAgent}' non è un agente dichiarato per input esterni.");

        var id = "ext_" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{e.Collector}|{e.ExternalId}")))[..20];
        var outcome = await _quarantine.ReadAsync(e.Tenant, e.Kind, e.Collector, e.Raw, ct).ConfigureAwait(false);
        if (outcome.Item is null)
            return (null, outcome.Reason);

        var reference = e.Reference;
        if (e.SocialPlatform is not null)
        {
            reference = "ref_" + id[4..16];
            await _references.AddAsync(new CollectedReference(reference, e.Tenant, "social", e.SocialPlatform, e.ExternalId, e.TargetAgent, _time.GetUtcNow()), ct).ConfigureAwait(false);
        }

        var text = outcome.Item.Render() + (reference is null ? string.Empty : $"\nPer rispondere usa il riferimento «{reference}» (non conosci né userai il contatto vero).");
        var message = new BusMessage(id, id, Ids.New("spn"), null, id, e.Tenant, BusAddress.SystemComponent(e.Collector), BusAddress.Agent(e.TargetAgent), MessageType.Task, NotificationPriority.Normal,
            TrustLevel.ExternalSanitized, JsonSerializer.SerializeToElement(new { testo = text, origine = e.Collector, riferimento = reference, segnali = outcome.Item.Signals }), null, null, null, _time.GetUtcNow());
        var result = await _bus.PublishAsync(message, ct).ConfigureAwait(false);
        return result.Accepted ? (id, null) : (null, result.Reason);
    }
}

/// <summary>
/// Il collector dei lead (codice, non un agente): rileva nel CRM i lead nuovi e li consegna all'agente di setting attraverso la quarantena (nome e fonte li ha scritti un terzo). L'id dell'evento
/// è il lead, quindi un nuovo giro non lo consegna due volte.
/// </summary>
public sealed class LeadCollector
{
    private readonly ICrmClient _crm;
    private readonly ExternalEventPipeline _pipeline;
    private readonly string _tenant;
    private readonly string _agent;
    private readonly TimeProvider _time;

    /// <summary>Compone il collector.</summary>
    public LeadCollector(ICrmClient crm, ExternalEventPipeline pipeline, string tenant, string agent, TimeProvider? time = null)
    {
        _crm = crm ?? throw new ArgumentNullException(nameof(crm));
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _tenant = tenant;
        _agent = agent;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Un giro: consegna i lead degli ultimi sette giorni non ancora consegnati. Restituisce gli id dei lead consegnati ora.</summary>
    public async Task<IReadOnlyList<string>> RunOnceAsync(CancellationToken ct = default)
    {
        var delivered = new List<string>();
        foreach (var lead in await _crm.NewLeadsAsync(_tenant, _time.GetUtcNow() - TimeSpan.FromDays(7), ct).ConfigureAwait(false))
        {
            if (lead.Stage != "nuovo")
                continue;
            var raw = $"Nuovo lead nel CRM. Nome: {lead.Name}. Fonte: {lead.Source}. Consenso WhatsApp: {(lead.Consent ? "sì" : "no")}.";
            var (id, _) = await _pipeline.IngestAsync(new ExternalEventPipeline.Event(_tenant, "collector.crm", "lead_message", "lead:" + lead.Id, raw, _agent, Reference: lead.Id), ct).ConfigureAwait(false);
            if (id is not null)
                delivered.Add(lead.Id);
        }
        return delivered;
    }
}
