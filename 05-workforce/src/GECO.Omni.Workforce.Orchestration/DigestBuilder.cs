using System.Globalization;
using System.Text;
using GECO.Omni.Workforce.Domain;

namespace GECO.Omni.Workforce.Orchestration;

/// <summary>
/// Costruisce i riepiloghi del CEO (FR report giornaliero e settimanale) <b>dall'audit, con codice</b>: nessun token, nessun agente. Lo stesso audit che ha la catena di hash
/// è la fonte, quindi il report non può raccontare ciò che non è successo. Mostra l'essenziale: lavoro fatto, costo, decisioni attese, cose bloccate e cambi all'organizzazione.
/// </summary>
public sealed class DigestBuilder
{
    private readonly IAuditQuery _audit;
    private readonly TimeZoneInfo _zone;

    /// <summary>Compone il costruttore di riepiloghi.</summary>
    /// <param name="audit">Sorgente degli eventi.</param>
    /// <param name="zone">Fuso orario per le date mostrate al CEO.</param>
    public DigestBuilder(IAuditQuery audit, TimeZoneInfo zone)
    {
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _zone = zone ?? throw new ArgumentNullException(nameof(zone));
    }

    /// <summary>Il riepilogo di un intervallo.</summary>
    /// <param name="tenant">Il tenant.</param>
    /// <param name="from">Inizio incluso.</param>
    /// <param name="to">Fine esclusa.</param>
    /// <param name="weekly">Vero per il formato settimanale (aggiunge il confronto con il periodo precedente).</param>
    /// <param name="ct">Annullamento.</param>
    public async Task<string> BuildAsync(string tenant, DateTimeOffset from, DateTimeOffset to, bool weekly, CancellationToken ct = default)
    {
        var current = Summarize(await _audit.GetRangeAsync(tenant, from, to, ct).ConfigureAwait(false));
        var sb = new StringBuilder();
        sb.Append(weekly ? "📊 Riepilogo della settimana " : "📊 Riepilogo del ")
            .Append(weekly ? $"{Day(from)} – {Day(to - TimeSpan.FromSeconds(1))}" : Day(to - TimeSpan.FromSeconds(1)));

        if (current.IsEmpty)
            return sb.Append("\nNessuna attività.").ToString();

        sb.Append("\n• Task: ").Append(Num(current.Completed)).Append(" completati");
        if (current.Failed > 0)
            sb.Append(", ").Append(Num(current.Failed)).Append(" falliti");
        foreach (var (agent, n) in current.CompletedByAgent.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(5))
            sb.Append("\n   – ").Append(agent).Append(": ").Append(Num(n));
        sb.Append("\n• Token usati: ").Append(Kilo(current.Tokens));
        if (weekly)
        {
            var span = to - from;
            var previous = Summarize(await _audit.GetRangeAsync(tenant, from - span, from, ct).ConfigureAwait(false));
            if (!previous.IsEmpty)
                sb.Append(" (settimana prima: ").Append(Kilo(previous.Tokens)).Append(", task completati ").Append(Num(previous.Completed)).Append(')');
        }
        if (current.ApprovalsRequested + current.ApprovalsGranted + current.ApprovalsDenied + current.ApprovalsExpired > 0)
            sb.Append("\n• Approvazioni: ").Append(Num(current.ApprovalsRequested)).Append(" richieste, ").Append(Num(current.ApprovalsGranted)).Append(" accettate, ")
                .Append(Num(current.ApprovalsDenied)).Append(" rifiutate, ").Append(Num(current.ApprovalsExpired)).Append(" scadute");
        if (current.WorkOpened + current.WorkMerged + current.WorkVerified + current.WorkFailedVerifications + current.MergeFailures > 0)
            sb.Append("\n• Work item: ").Append(Num(current.WorkOpened)).Append(" aperti, ").Append(Num(current.WorkMerged)).Append(" uniti, ").Append(Num(current.WorkVerified)).Append(" verifiche (")
                .Append(Num(current.WorkFailedVerifications)).Append(" con problemi)").Append(current.MergeFailures > 0 ? $", {Num(current.MergeFailures)} merge non riusciti" : string.Empty);
        if (current.Blocked > 0)
            sb.Append("\n• Azioni bloccate dalle regole: ").Append(Num(current.Blocked));
        if (current.SecurityAlerts > 0)
            sb.Append("\n⚠️ Allarmi di sicurezza: ").Append(Num(current.SecurityAlerts)).Append(" (guarda /trace o l'audit)");
        if (current.BudgetExhausted.Count > 0)
            sb.Append("\n⚠️ Budget esaurito: ").Append(string.Join(", ", current.BudgetExhausted.OrderBy(a => a, StringComparer.Ordinal)));
        foreach (var change in current.OrgChanges)
            sb.Append("\n• ").Append(change);
        return sb.ToString();
    }

    /// <summary>
    /// Il documento settimanale di un reparto (doc 12 §8): avanzamento, qualità, rischi, consumi. Costruito dall'audit, in Markdown. Il «report verso il cliente» è un'altra cosa:
    /// lo scrive il PM e parte solo dopo il ✅ del CEO.
    /// </summary>
    /// <param name="tenant">Il reparto.</param>
    /// <param name="name">Il nome da mostrare.</param>
    /// <param name="from">Inizio (incluso).</param>
    /// <param name="to">Fine (esclusa).</param>
    /// <param name="ct">Annullamento.</param>
    public async Task<string> BuildWeeklyDocumentAsync(string tenant, string name, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
    {
        var week = Summarize(await _audit.GetRangeAsync(tenant, from, to, ct).ConfigureAwait(false));
        var before = Summarize(await _audit.GetRangeAsync(tenant, from - (to - from), from, ct).ConfigureAwait(false));
        var sb = new StringBuilder();
        sb.Append("# ").Append(name).Append(" — settimana ").Append(Day(from)).Append(" – ").Append(Day(to - TimeSpan.FromSeconds(1))).Append("\n\n");
        sb.Append("## Avanzamento\n- Work item aperti: ").Append(Num(week.WorkOpened)).Append(" (settimana prima: ").Append(Num(before.WorkOpened)).Append(")\n");
        sb.Append("- Work item uniti (velocity): ").Append(Num(week.WorkMerged)).Append(" (settimana prima: ").Append(Num(before.WorkMerged)).Append(")\n");
        sb.Append("- Task degli agenti completati: ").Append(Num(week.Completed)).Append(", falliti: ").Append(Num(week.Failed)).Append("\n\n");
        sb.Append("## Qualità\n- Verifiche eseguite dal control plane: ").Append(Num(week.WorkVerified)).Append(", con problemi: ").Append(Num(week.WorkFailedVerifications)).Append("\n");
        sb.Append("- Merge non riusciti: ").Append(Num(week.MergeFailures)).Append("\n\n");
        sb.Append("## Rischi\n- Azioni bloccate dalle regole: ").Append(Num(week.Blocked)).Append("\n- Allarmi di sicurezza: ").Append(Num(week.SecurityAlerts)).Append("\n");
        if (week.BudgetExhausted.Count > 0)
            sb.Append("- Budget esaurito: ").Append(string.Join(", ", week.BudgetExhausted.Distinct(StringComparer.Ordinal).OrderBy(a => a, StringComparer.Ordinal))).Append('\n');
        sb.Append("\n## Consumi\n- Token: ").Append(Kilo(week.Tokens)).Append(" (settimana prima: ").Append(Kilo(before.Tokens)).Append(")\n");
        sb.Append("- Approvazioni: ").Append(Num(week.ApprovalsRequested)).Append(" richieste, ").Append(Num(week.ApprovalsGranted)).Append(" accettate, ").Append(Num(week.ApprovalsDenied)).Append(" rifiutate\n");
        foreach (var (agent, n) in week.CompletedByAgent.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal))
            sb.Append("  - ").Append(agent).Append(": ").Append(Num(n)).Append(" task\n");
        return sb.ToString();
    }

    private static Summary Summarize(IReadOnlyList<RecordedAuditEvent> events)
    {
        var s = new Summary();
        foreach (var r in events)
        {
            var e = r.Event;
            switch (e.Type)
            {
                case AuditEventTypes.TaskCompleted:
                    s.Completed++;
                    var agent = e.Actor.StartsWith("agent:", StringComparison.Ordinal) ? e.Actor[6..] : e.Actor;
                    s.CompletedByAgent[agent] = s.CompletedByAgent.GetValueOrDefault(agent) + 1;
                    break;
                case AuditEventTypes.TaskFailed: s.Failed++; break;
                case AuditEventTypes.ApprovalRequested: s.ApprovalsRequested++; break;
                case AuditEventTypes.ApprovalGranted: s.ApprovalsGranted++; break;
                case AuditEventTypes.ApprovalDenied: s.ApprovalsDenied++; break;
                case AuditEventTypes.ApprovalExpired: s.ApprovalsExpired++; break;
                case AuditEventTypes.ToolBlocked: s.Blocked++; break;
                case AuditEventTypes.SecurityAlert: s.SecurityAlerts++; break;
                case AuditEventTypes.BudgetExhausted: s.BudgetExhausted.Add(e.SubjectId); break;
                case "work.opened": s.WorkOpened++; break;
                case "work.merged": s.WorkMerged++; break;
                case "work.merge_failed": s.MergeFailures++; break;
                case "work.verified":
                    s.WorkVerified++;
                    if (e.Data is { ValueKind: System.Text.Json.JsonValueKind.Object } d && (d.TryGetProperty("build", out var b) && b.ValueKind == System.Text.Json.JsonValueKind.False
                        || d.TryGetProperty("test_rossi", out var red) && red.ValueKind == System.Text.Json.JsonValueKind.Number && red.GetInt32() > 0))
                        s.WorkFailedVerifications++;
                    break;
                case "org.hired": s.OrgChanges.Add($"Assunto {e.SubjectId} (in prova)"); break;
                case AuditEventTypes.AgentStateChanged: s.OrgChanges.Add($"{e.SubjectId}: cambio di stato"); break;
            }
            if (e.Usage is { } u && e.Type == AuditEventTypes.AgentRun)
                s.Tokens += u.InputTokens + u.OutputTokens + u.CacheCreationTokens;
        }
        return s;
    }

    private string Day(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, _zone).ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("it-IT"));

    private static string Num(long n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Kilo(long tokens) => tokens >= 1000 ? (tokens / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "k" : Num(tokens);

    private sealed class Summary
    {
        public long Completed, Failed, Tokens, ApprovalsRequested, ApprovalsGranted, ApprovalsDenied, ApprovalsExpired, Blocked, SecurityAlerts, WorkOpened, WorkMerged, WorkVerified, WorkFailedVerifications, MergeFailures;
        public Dictionary<string, long> CompletedByAgent { get; } = new(StringComparer.Ordinal);
        public List<string> BudgetExhausted { get; } = [];
        public List<string> OrgChanges { get; } = [];
        public bool IsEmpty => WorkOpened + WorkMerged + WorkVerified + MergeFailures + Completed + Failed + ApprovalsRequested + ApprovalsGranted + ApprovalsDenied + ApprovalsExpired + Blocked + SecurityAlerts + Tokens == 0
            && BudgetExhausted.Count == 0 && OrgChanges.Count == 0;
    }
}
