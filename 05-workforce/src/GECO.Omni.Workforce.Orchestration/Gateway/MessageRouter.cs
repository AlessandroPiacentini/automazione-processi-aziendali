using System.Text.RegularExpressions;
using GECO.Omni.Workforce.Registry;

namespace GECO.Omni.Workforce.Orchestration.Gateway;

/// <summary>Come il Router ha deciso.</summary>
public enum RouteKind
{
    /// <summary>Destinatario deciso: <see cref="RouteDecision.AgentId"/>.</summary>
    Agent,

    /// <summary>Non si capisce: chiedere al CEO fra <see cref="RouteDecision.Candidates"/> (livello 5).</summary>
    Ambiguous,

    /// <summary>Non c'è nessun agente a cui girarlo.</summary>
    NoTarget,
}

/// <summary>L'esito dell'instradamento di un messaggio del CEO.</summary>
/// <param name="Kind">Esito.</param>
/// <param name="Level">Quale livello ha deciso: <c>prefix</c> (2), <c>rule</c> (3), <c>classifier</c> (4), <c>ask</c> (5): serve a misurare NFR-008.</param>
/// <param name="AgentId">Il destinatario, se deciso.</param>
/// <param name="Text">Il testo da consegnare all'agente (senza il prefisso).</param>
/// <param name="Candidates">I destinatari possibili, se ambiguo.</param>
public sealed record RouteDecision(RouteKind Kind, string Level, string? AgentId, string Text, IReadOnlyList<RoutingTarget> Candidates);

/// <summary>Una regola per parole chiave (livello 3): se il messaggio contiene le parole, va a quell'agente.</summary>
/// <param name="AgentId">Destinatario.</param>
/// <param name="Keywords">Parole o radici (confronto senza maiuscole, per sottostringa).</param>
public sealed record RoutingRule(string AgentId, IReadOnlyList<string> Keywords);

/// <summary>
/// Il Router dei messaggi <b>nuovi</b> del CEO (doc 07 §4). I reply e i pulsanti non passano di qui (livello 1, <see cref="CeoGateway"/>,
/// 0 token). Poi: 2) prefisso <c>@agente</c> — 3) regole per parole chiave — 4) classificatore LLM, solo se i primi non decidono e
/// con confidenza sopra soglia — 5) si chiede al CEO. Il destinatario è sempre un agente in servizio che accetta task; il testo
/// consegnato è <b>quello del CEO</b>, mai la riformulazione del classificatore.
/// </summary>
public sealed class MessageRouter
{
    private readonly ManifestRegistry _registry;
    private readonly IReadOnlyList<RoutingRule> _rules;
    private readonly IIntentClassifier? _classifier;
    private readonly GatewayOptions _options;

    /// <summary>Crea il Router.</summary>
    public MessageRouter(ManifestRegistry registry, IReadOnlyList<RoutingRule> rules, IIntentClassifier? classifier, GatewayOptions options)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _classifier = classifier;
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>Gli agenti staff con cui il CEO parla direttamente (gli altri, come la quarantena, non sono destinatari dei suoi messaggi).</summary>
    private static readonly HashSet<string> CeoReachableStaff = new(["staff.hr"], StringComparer.Ordinal);

    /// <summary>Gli agenti a cui si può girare un task.</summary>
    public IReadOnlyList<RoutingTarget> Targets() =>
        _registry.Manifests
            .Where(m => m.Tenant == _options.DefaultTenant && m.State is AgentState.Active or AgentState.Probation && (m.Livello != "staff" || CeoReachableStaff.Contains(m.Id)) && !m.Runtime.SoloSuEscalation
                        && m.Trigger.Any(t => t.ValueKind == System.Text.Json.JsonValueKind.String && t.GetString() == "bus:task"))
            .OrderBy(m => m.Id, StringComparer.Ordinal)
            .Select(m => new RoutingTarget(m.Id, m.Nome, Line(m.Mansione)))
            .ToList();

    /// <summary>Instrada un messaggio nuovo.</summary>
    public async ValueTask<RouteDecision> RouteAsync(string text, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        var targets = Targets();
        if (targets.Count == 0)
            return new RouteDecision(RouteKind.NoTarget, "ask", null, text, []);

        // 2) prefisso @agente
        var prefix = Prefix.Match(text);
        if (prefix.Success)
        {
            var resolved = Resolve(prefix.Groups[1].Value, targets);
            var rest = prefix.Groups[2].Value.Trim();
            if (resolved is not null && rest.Length > 0)
                return new RouteDecision(RouteKind.Agent, "prefix", resolved, rest, targets);
        }

        // 2b) la porta d'ingresso: il CEO parla con il suo direttore, che capisce e passa. Niente regole né domande «a chi lo giro?».
        if (_options.FrontDoorAgent is { } door && _registry.Manifests.Any(m => m.Tenant == _options.DefaultTenant && m.Id == door && m.State is AgentState.Active or AgentState.Probation))
            return new RouteDecision(RouteKind.Agent, "front-door", door, text, targets);

        // 3) regole per parole chiave
        var lower = text.ToLowerInvariant();
        var hits = _rules
            .Where(r => targets.Any(t => t.AgentId == r.AgentId))
            .Select(r => (r.AgentId, Score: r.Keywords.Count(k => !string.IsNullOrWhiteSpace(k) && lower.Contains(k.ToLowerInvariant(), StringComparison.Ordinal))))
            .Where(h => h.Score > 0)
            .GroupBy(h => h.AgentId)
            .Select(g => (AgentId: g.Key, Score: g.Sum(x => x.Score)))
            .OrderByDescending(h => h.Score)
            .ToList();
        if (hits.Count == 1 || (hits.Count > 1 && hits[0].Score > hits[1].Score))
            return new RouteDecision(RouteKind.Agent, "rule", hits[0].AgentId, text, targets);

        // 4) classificatore (output non fidato: solo un destinatario elencato, solo sopra soglia)
        var candidates = hits.Count > 1 ? targets.Where(t => hits.Any(h => h.AgentId == t.AgentId)).ToList() : targets;
        if (_classifier is not null)
        {
            IntentClassification? c = null;
            try { c = await _classifier.ClassifyAsync(text, targets, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { /* un classificatore guasto non ferma il CEO: si chiede */ }
            if (c is not null && c.Confidence >= _options.MinClassifierConfidence && !double.IsNaN(c.Confidence) && targets.Any(t => t.AgentId == c.To))
                return new RouteDecision(RouteKind.Agent, "classifier", c.To, text, targets);
        }

        // 5) si chiede al CEO
        return new RouteDecision(RouteKind.Ambiguous, "ask", null, text, candidates);
    }

    private string? Resolve(string alias, IReadOnlyList<RoutingTarget> targets)
    {
        alias = alias.ToLowerInvariant();
        var exact = targets.Where(t => t.AgentId == alias).ToList();
        if (exact.Count == 1)
            return exact[0].AgentId;
        var bySegment = targets.Where(t => t.AgentId.Split('.')[^1] == alias).ToList();
        return bySegment.Count == 1 ? bySegment[0].AgentId : null;
    }

    private static string Line(string text)
    {
        var one = Regex.Replace(text.Trim(), @"\s+", " ");
        return one.Length <= 160 ? one : one[..160] + "…";
    }

    private static readonly Regex Prefix = new(@"\A@([a-z0-9][a-z0-9.\-]*)\s+(.+)\z", RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
}
