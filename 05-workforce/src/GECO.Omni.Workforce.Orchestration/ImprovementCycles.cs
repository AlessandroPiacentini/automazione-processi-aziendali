using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Registry;

namespace GECO.Omni.Workforce.Orchestration;

/// <summary>
/// I sei cicli di self-improvement (doc 11 §1) come <b>funzioni pure sull'audit</b>: nessun token, nessun agente, nessuna modifica. Producono bozze di proposta; la pipeline le valuta, e solo il CEO le approva.
/// Le uniche fonti sono il feedback del CEO e le metriche interne: nessun contenuto esterno entra mai (doc 08 §6).
/// </summary>
public static class ImprovementCycles
{
    private const string ModificationPrefix = "Il CEO ha chiesto una modifica:";

    private static readonly HashSet<string> Stopwords = new(StringComparer.Ordinal)
    {
        "della", "delle", "degli", "dello", "nella", "nelle", "sono", "come", "anche", "quando", "dove", "questo", "questa", "questi", "queste", "prima", "dopo", "ogni", "sempre", "mai", "tutti", "tutte", "senza", "ancora", "troppo", "molto", "meno",
    };

    // ───────────── C1: lezioni dal feedback ─────────────

    /// <summary>Dopo tre correzioni simili del CEO a uno stesso agente propone una regola nelle sue istruzioni.</summary>
    /// <param name="events">Eventi dell'audit.</param>
    /// <param name="manifests">Gli agenti di oggi.</param>
    /// <param name="minRecurrences">Quante volte deve ricorrere (default 3).</param>
    public static IReadOnlyList<ProposalDraft> Lessons(IReadOnlyList<RecordedAuditEvent> events, IReadOnlyCollection<AgentManifest> manifests, int minRecurrences = 3)
    {
        var drafts = new List<ProposalDraft>();
        foreach (var group in events.Where(e => e.Event.Type == AuditEventTypes.ApprovalModified && KpiCalculator.AgentOf(e.Event) is not null).GroupBy(e => (e.Event.Tenant, Agent: KpiCalculator.AgentOf(e.Event)!)))
        {
            var manifest = manifests.FirstOrDefault(m => m.Tenant == group.Key.Tenant && m.Id == group.Key.Agent);
            if (manifest is null)
                continue;
            var notes = group.OrderBy(e => e.Timestamp).Select(e => NoteOf(e.Event)).Where(n => n is { Length: >= 10 }).Select(n => n!).ToList();
            foreach (var cluster in Cluster(notes).Where(c => c.Count >= minRecurrences))
            {
                var lesson = LessonText(cluster[^1]);
                if (manifest.IstruzioniExtra?.Contains(lesson, StringComparison.OrdinalIgnoreCase) == true)
                    continue;
                drafts.Add(new ProposalDraft("C1", group.Key.Tenant, group.Key.Agent, $"Lezione per {group.Key.Agent}: {Short(lesson, 50)}",
                    $"Il CEO ha corretto {cluster.Count} volte in modo simile le azioni di {group.Key.Agent}: la correzione diventa una regola nelle sue istruzioni.",
                    [.. cluster.TakeLast(3).Select(n => new Evidence("ceo_feedback", n))], [new PatchOp(PatchKind.AddInstruction, lesson)]));
            }
        }
        return drafts;
    }

    private static string? NoteOf(WorkforceAuditEvent e)
    {
        var rationale = e.Decision?.Rationale;
        if (rationale is null || !rationale.StartsWith(ModificationPrefix, StringComparison.Ordinal))
            return null;
        return Regex.Replace(rationale[ModificationPrefix.Length..], @"\s+", " ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)).Trim();
    }

    private static string LessonText(string note)
    {
        var clean = note.Trim().TrimEnd('.', ';', ' ');
        var text = "Lezione dal CEO: " + char.ToLowerInvariant(clean[0]) + clean[1..] + ".";
        return text.Length <= 300 ? text : text[..297] + "…";
    }

    /// <summary>Raggruppa le note per somiglianza (parole in comune).</summary>
    private static List<List<string>> Cluster(IReadOnlyList<string> notes)
    {
        // Una nota entra in un gruppo se somiglia ad ALMENO UNA delle sue note (catena di somiglianze), non alla somma di tutte.
        var clusters = new List<List<(string Note, HashSet<string> Tokens)>>();
        foreach (var note in notes)
        {
            var tokens = Tokens(note);
            var home = clusters.FindIndex(c => c.Any(m => Jaccard(m.Tokens, tokens) >= 0.35));
            if (home < 0)
                clusters.Add([(note, tokens)]);
            else
                clusters[home].Add((note, tokens));
        }
        return [.. clusters.Select(c => c.Select(m => m.Note).ToList())];
    }

    private static HashSet<string> Tokens(string text) =>
        [.. Regex.Split(text.ToLowerInvariant(), @"[^\p{L}\p{N}]+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)).Where(t => t.Length > 3 && !Stopwords.Contains(t))];

    private static double Jaccard(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 || b.Count == 0)
            return 0;
        var inter = a.Intersect(b).Count();
        return (double)inter / (a.Count + b.Count - inter);
    }

    // ───────────── C2: performance review ─────────────

    /// <summary>Il rapporto settimanale per agente e le segnalazioni (senza modifiche automatiche).</summary>
    /// <param name="events">Eventi della settimana.</param>
    /// <param name="manifests">Gli agenti.</param>
    public static (string Report, IReadOnlyList<ProposalDraft> Flags) Review(IReadOnlyList<RecordedAuditEvent> events, IReadOnlyCollection<AgentManifest> manifests)
    {
        var sb = new StringBuilder("📈 Performance review della settimana");
        var flags = new List<ProposalDraft>();
        foreach (var m in manifests.Where(m => m.State() is AgentState.Active or AgentState.Probation).OrderBy(m => m.Tenant, StringComparer.Ordinal).ThenBy(m => m.Id, StringComparer.Ordinal))
        {
            var k = KpiCalculator.Compute(events.Where(e => e.Event.Tenant == m.Tenant), m.Id);
            if (k.Tasks + k.ApprovalsDecided == 0)
                continue;
            sb.Append($"\n• {m.Id}: {k.Tasks} task");
            if (k.FailRate is { } f)
                sb.Append($", {(f * 100).ToString("0", CultureInfo.InvariantCulture)}% falliti");
            if (k.FirstPassRate is { } p)
                sb.Append($", approvazioni al primo colpo {(p * 100).ToString("0", CultureInfo.InvariantCulture)}% ({k.ApprovalsDecided})");
            sb.Append($", {(k.Tokens / 1000.0).ToString("0.#", CultureInfo.InvariantCulture)}k token");
            if (k.FirstPassRate is < 0.6 && k.ApprovalsDecided >= 10)
                flags.Add(new ProposalDraft("C2", m.Tenant, m.Id, $"Revisione di {m.Id}: troppe correzioni", $"Solo il {(k.FirstPassRate.Value * 100):0}% delle approvazioni è al primo colpo su {k.ApprovalsDecided}: conviene rivedere le istruzioni.",
                    [new Evidence("audit_metric", $"approvazioni al primo colpo {k.ApprovalsFirstTime}/{k.ApprovalsDecided}")], [], "Rivedere le istruzioni dell'agente alla luce delle ultime correzioni del CEO (vedi /trace e le approvazioni modificate)."));
            if (k.FailRate is > 0.3 && k.Tasks >= 10)
                flags.Add(new ProposalDraft("C2", m.Tenant, m.Id, $"Revisione di {m.Id}: troppi task falliti", $"{(k.FailRate.Value * 100):0}% di task falliti su {k.Tasks}.",
                    [new Evidence("audit_metric", $"task falliti {k.Failed}/{k.Tasks}")], [], "Analizzare i fallimenti (motivi nell'audit) prima di cambiare modello o istruzioni."));
        }
        return (sb.ToString(), flags);
    }

    // ───────────── C3: skill e script dalle sequenze ripetute ─────────────

    /// <summary>Sequenze di tool call che si ripetono identiche in molti task: candidate a diventare una skill o uno script deterministico (rapporto, nessuna modifica).</summary>
    /// <param name="events">Eventi.</param>
    /// <param name="minTraces">In quanti task distinti (default 5).</param>
    public static IReadOnlyList<ProposalDraft> Skills(IReadOnlyList<RecordedAuditEvent> events, int minTraces = 5)
    {
        var drafts = new List<ProposalDraft>();
        foreach (var byAgent in events.Where(e => e.Event.Type == AuditEventTypes.ToolAllowed && e.Event.TraceId is not null && !e.Event.SubjectId.StartsWith(BusToolDefinitions.Prefix, StringComparison.Ordinal))
                     .GroupBy(e => (e.Event.Tenant, e.Event.Actor)))
        {
            var sequences = byAgent.GroupBy(e => e.Event.TraceId!).Select(g => Collapse(g.OrderBy(e => e.Timestamp).Select(e => e.Event.SubjectId))).Where(s => s.Count >= 3).ToList();
            var best = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var sequence in sequences)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (var n = 3; n <= Math.Min(5, sequence.Count); n++)
                    for (var i = 0; i + n <= sequence.Count; i++)
                        seen.Add(string.Join(" → ", sequence.Skip(i).Take(n)));
                foreach (var gram in seen)
                    best[gram] = best.GetValueOrDefault(gram) + 1;
            }
            var winner = best.Where(kv => kv.Value >= minTraces).OrderByDescending(kv => kv.Key.Split(" → ").Length).ThenByDescending(kv => kv.Value).FirstOrDefault();
            if (winner.Key is null)
                continue;
            var agent = byAgent.Key.Actor.StartsWith("agent:", StringComparison.Ordinal) ? byAgent.Key.Actor[6..] : byAgent.Key.Actor;
            drafts.Add(new ProposalDraft("C3", byAgent.Key.Tenant, agent, $"Sequenza ripetuta di {agent}", $"La stessa sequenza di tool compare in {winner.Value} task: un'abitudine che può diventare una skill o uno script deterministico (zero token).",
                [new Evidence("audit_metric", winner.Key)], [], $"Sequenza: {winner.Key} (in {winner.Value} task)."));
        }
        return drafts;
    }

    private static List<string> Collapse(IEnumerable<string> tools)
    {
        var list = new List<string>();
        foreach (var t in tools)
            if (list.Count == 0 || list[^1] != t)
                list.Add(t);
        return list;
    }

    // ───────────── C4: scala di fiducia ─────────────

    /// <summary>Dopo N approvazioni consecutive senza modifiche propone di passare una capability da «con approvazione» a «consentiti». Mai una capability critica.</summary>
    /// <param name="events">Eventi.</param>
    /// <param name="manifests">Gli agenti.</param>
    /// <param name="catalog">Il catalogo dei permessi.</param>
    /// <param name="threshold">Quante approvazioni consecutive (default 20).</param>
    public static IReadOnlyList<ProposalDraft> Trust(IReadOnlyList<RecordedAuditEvent> events, IReadOnlyCollection<AgentManifest> manifests, CapabilityCatalog catalog, int threshold = 20)
    {
        var drafts = new List<ProposalDraft>();
        var decisions = events.Where(e => e.Event.Type is AuditEventTypes.ApprovalGranted or AuditEventTypes.ApprovalModified or AuditEventTypes.ApprovalDenied).OrderBy(e => e.Timestamp).ToList();
        foreach (var m in manifests.Where(m => m.State() == AgentState.Active))
        {
            var parent = m.RiportaA is null ? null : manifests.FirstOrDefault(p => p.Tenant == m.Tenant && p.Id == m.RiportaA);
            foreach (var capability in m.Permessi.Approvazione)
            {
                var definition = catalog.Find(capability);
                if (definition is null || definition.Risk == CapabilityRisk.Critical)
                    continue; // le capability critiche non sono mai promuovibili
                if (parent is not null && !parent.Permessi.Consentiti.Contains(capability, StringComparer.Ordinal))
                    continue; // ORG-4: prima il responsabile, con il suo ✅
                var mine = decisions.Where(e => e.Event.Tenant == m.Tenant && KpiCalculator.AgentOf(e.Event) == m.Id && KpiCalculator.CapabilityOf(e.Event) == capability).ToList();
                var streak = 0;
                for (var i = mine.Count - 1; i >= 0 && mine[i].Event.Type == AuditEventTypes.ApprovalGranted; i--)
                    streak++;
                if (streak >= threshold)
                    drafts.Add(new ProposalDraft("C4", m.Tenant, m.Id, $"Fiducia: {m.Id} può fare «{capability}» da solo",
                        $"{streak} approvazioni consecutive senza modifiche per «{capability}». Se la proposta passa, l'agente la esegue senza chiedere; al primo errore torna con approvazione.",
                        [new Evidence("audit_metric", $"{streak} approvazioni di fila per {capability} (soglia {threshold})")], [new PatchOp(PatchKind.PromoteCapability, capability)]));
            }
        }
        return drafts;
    }

    // ───────────── C5: ottimizzazione dei costi ─────────────

    /// <summary>Downgrade del modello dove la qualità è alta e il consumo è alto; upgrade dove i fallimenti sono molti.</summary>
    /// <param name="events">Eventi.</param>
    /// <param name="manifests">Gli agenti.</param>
    public static IReadOnlyList<ProposalDraft> Costs(IReadOnlyList<RecordedAuditEvent> events, IReadOnlyCollection<AgentManifest> manifests)
    {
        var drafts = new List<ProposalDraft>();
        foreach (var m in manifests.Where(m => m.State() == AgentState.Active))
        {
            var k = KpiCalculator.Compute(events.Where(e => e.Event.Tenant == m.Tenant), m.Id);
            var perTask = k.Tasks == 0 ? 0 : k.Tokens / k.Tasks;
            if (m.Modello.Default == "sonnet" && k.Tasks >= 20 && k.Failed == 0 && (k.FirstPassRate is null || k.FirstPassRate >= 0.95) && perTask >= 20_000)
                drafts.Add(new ProposalDraft("C5", m.Tenant, m.Id, $"Costi: {m.Id} da Sonnet a Haiku", $"{k.Tasks} task senza fallimenti e {perTask:N0} token per task in media: un modello più leggero potrebbe bastare. L'eval deve confermare la qualità.",
                    [new Evidence("audit_metric", $"{k.Tasks} task, 0 falliti, {perTask:N0} token/task")], [new PatchOp(PatchKind.SetModel, "haiku")]));
            else if (m.Modello.Default == "haiku" && k.Tasks >= 10 && k.FailRate is >= 0.3)
                drafts.Add(new ProposalDraft("C5", m.Tenant, m.Id, $"Qualità: {m.Id} da Haiku a Sonnet", $"{(k.FailRate.Value * 100):0}% di task falliti su {k.Tasks}: serve un modello più capace.",
                    [new Evidence("audit_metric", $"task falliti {k.Failed}/{k.Tasks}")], [new PatchOp(PatchKind.SetModel, "sonnet")]));
        }
        return drafts;
    }

    // ───────────── C6: evoluzione organizzativa ─────────────

    /// <summary>Carico e budget di un mese: segnala dove dividere, dove accorpare (rapporto: le assunzioni passano da HR e dal CEO).</summary>
    /// <param name="events">Eventi del periodo.</param>
    /// <param name="manifests">Gli agenti.</param>
    /// <param name="days">Giorni del periodo.</param>
    public static IReadOnlyList<ProposalDraft> Organization(IReadOnlyList<RecordedAuditEvent> events, IReadOnlyCollection<AgentManifest> manifests, int days = 30)
    {
        var drafts = new List<ProposalDraft>();
        foreach (var m in manifests.Where(m => m.State() == AgentState.Active && m.Budget.TokenGiorno > 0 && m.Livello != "staff"))
        {
            var k = KpiCalculator.Compute(events.Where(e => e.Event.Tenant == m.Tenant), m.Id);
            var use = (double)k.Tokens / ((double)m.Budget.TokenGiorno * days);
            if (use >= 0.9 && k.Tasks >= 20)
                drafts.Add(new ProposalDraft("C6", m.Tenant, m.Id, $"Organizzazione: {m.Id} è saturo", $"{use:P0} del budget in {days} giorni e {k.Tasks} task: valutare un secondo agente (HR) o un budget più alto.",
                    [new Evidence("audit_metric", $"{k.Tokens:N0} token su {(long)m.Budget.TokenGiorno * days:N0} disponibili")], [], "Chiedere a HR una proposta di assunzione per dividere il carico."));
            else if (use < 0.05 && k.Tasks < 3)
                drafts.Add(new ProposalDraft("C6", m.Tenant, m.Id, $"Organizzazione: {m.Id} è quasi inattivo", $"{use:P1} del budget e {k.Tasks} task in {days} giorni: valutare di accorparlo o sospenderlo.",
                    [new Evidence("audit_metric", $"{k.Tasks} task in {days} giorni")], [], "Valutare /sospendi o l'accorpamento con un altro agente."));
        }
        return drafts;
    }

    private static string Short(string text, int max) => text.Length <= max ? text : text[..max] + "…";

    private static AgentState State(this AgentManifest m) => m.Stato switch
    {
        "attivo" => AgentState.Active,
        "prova" => AgentState.Probation,
        "sospeso" => AgentState.Suspended,
        "licenziato" => AgentState.Retired,
        _ => AgentState.Draft,
    };
}
