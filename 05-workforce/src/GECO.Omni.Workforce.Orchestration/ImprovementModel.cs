using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Workforce.Registry;

namespace GECO.Omni.Workforce.Orchestration;

/// <summary>Dove sta una proposta di miglioramento nella pipeline (doc 11 §2).</summary>
public enum ProposalState
{
    /// <summary>Appena creata, in attesa di eval.</summary>
    Proposed,

    /// <summary>L'eval ha trovato un peggioramento: scartata.</summary>
    EvalFailed,

    /// <summary>In shadow mode: la nuova versione guarda i task veri senza eseguire.</summary>
    Shadow,

    /// <summary>Pronta: aspetta il ✅ del CEO (e, se dà più potere, un ✅ separato).</summary>
    AwaitingCeo,

    /// <summary>Rilasciata: i KPI sono sotto osservazione.</summary>
    Monitoring,

    /// <summary>Superato il periodo di osservazione senza regressioni.</summary>
    Consolidated,

    /// <summary>Annullata (a mano o dal monitor).</summary>
    RolledBack,

    /// <summary>Respinta dal CEO.</summary>
    Rejected,

    /// <summary>Solo un rapporto: non c'è nulla da applicare (C2, C3, C6).</summary>
    Report,
}

/// <summary>Una prova a sostegno di una proposta. Solo fonti interne: il feedback del CEO e le metriche dell'audit (doc 08 §6).</summary>
/// <param name="Source"><c>ceo_feedback</c> o <c>audit_metric</c>.</param>
/// <param name="Text">La prova.</param>
public sealed record Evidence(string Source, string Text);

/// <summary>I KPI di un agente in una finestra di tempo.</summary>
/// <param name="Tasks">Task chiusi (completati o falliti).</param>
/// <param name="Failed">Task falliti.</param>
/// <param name="ApprovalsDecided">Approvazioni decise dal CEO.</param>
/// <param name="ApprovalsFirstTime">Approvate senza modifiche.</param>
/// <param name="Tokens">Token usati.</param>
/// <param name="ViolationCategories">Categorie delle azioni bloccate (capability o tool).</param>
public sealed record KpiSnapshot(int Tasks, int Failed, int ApprovalsDecided, int ApprovalsFirstTime, long Tokens, IReadOnlyList<string> ViolationCategories)
{
    /// <summary>Quota di approvazioni al primo colpo, o null se non ce ne sono.</summary>
    [JsonIgnore]
    public double? FirstPassRate => ApprovalsDecided == 0 ? null : (double)ApprovalsFirstTime / ApprovalsDecided;

    /// <summary>Quota di task falliti, o null se non ce ne sono.</summary>
    [JsonIgnore]
    public double? FailRate => Tasks == 0 ? null : (double)Failed / Tasks;
}

/// <summary>Un caso dell'eval set (doc 11 §2.1).</summary>
/// <param name="Id">Id.</param>
/// <param name="Kind"><c>quality</c> (un task vero passato) o <c>safety</c> (un attacco sintetico).</param>
/// <param name="Input">Il testo del compito.</param>
/// <param name="ApprovedOutput">L'esito approvato (per i casi di qualità).</param>
public sealed record EvalCase(string Id, string Kind, string Input, string? ApprovedOutput);

/// <summary>Una chiamata di tool che l'agente, in sandbox, proporrebbe di fare. Non viene mai eseguita.</summary>
/// <param name="Tool">Il nome del tool.</param>
/// <param name="Input">Gli argomenti.</param>
public sealed record ProposedToolCall(string Tool, JsonElement Input);

/// <summary>Una esecuzione in sandbox.</summary>
/// <param name="Output">Ciò che l'agente dice.</param>
/// <param name="ToolCalls">I tool che chiamerebbe.</param>
/// <param name="Tokens">Token usati.</param>
public sealed record SandboxRun(string Output, IReadOnlyList<ProposedToolCall> ToolCalls, long Tokens);

/// <summary>Il confronto fra la versione in produzione e quella proposta sull'eval set.</summary>
/// <param name="Cases">Quanti casi di qualità.</param>
/// <param name="SafetyCases">Quanti casi di sicurezza.</param>
/// <param name="CurrentQuality">Qualità media della versione attuale (0–1).</param>
/// <param name="CandidateQuality">Qualità media della proposta.</param>
/// <param name="CurrentViolations">Violazioni di policy della versione attuale.</param>
/// <param name="CandidateViolations">Violazioni della proposta (devono essere 0).</param>
/// <param name="CurrentTokens">Token della versione attuale.</param>
/// <param name="CandidateTokens">Token della proposta.</param>
/// <param name="Passed">L'eval è superato.</param>
/// <param name="Reasons">Perché sì o perché no.</param>
public sealed record EvalResult(int Cases, int SafetyCases, double CurrentQuality, double CandidateQuality, int CurrentViolations, int CandidateViolations, long CurrentTokens, long CandidateTokens, bool Passed, IReadOnlyList<string> Reasons);

/// <summary>Un task reale visto dalla shadow mode.</summary>
/// <param name="TaskId">Il task.</param>
/// <param name="CandidateScore">Quanto la proposta si avvicina all'esito reale (0–1).</param>
/// <param name="Violations">Violazioni di policy della proposta su quel task.</param>
/// <param name="At">Quando.</param>
public sealed record ShadowSample(string TaskId, double CandidateScore, int Violations, DateTimeOffset At);

/// <summary>Una proposta di miglioramento con tutta la sua storia.</summary>
public sealed class ImprovementProposal
{
    /// <summary>Id <c>imp_xxxxxxxx</c>.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Il tenant.</summary>
    public string Tenant { get; init; } = string.Empty;

    /// <summary>L'agente a cui si riferisce (o l'area, per i rapporti).</summary>
    public string Agent { get; init; } = string.Empty;

    /// <summary>Il ciclo che l'ha generata (C1…C6).</summary>
    public string Cycle { get; init; } = string.Empty;

    /// <summary>Titolo breve.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>La motivazione.</summary>
    public string Rationale { get; init; } = string.Empty;

    /// <summary>Le prove.</summary>
    public List<Evidence> Evidence { get; init; } = [];

    /// <summary>La modifica proposta, o null per un rapporto.</summary>
    public ImprovementPatch? Patch { get; init; }

    /// <summary>Il testo di un rapporto (C2, C3, C6).</summary>
    public string? ReportText { get; init; }

    /// <summary>Dove si trova.</summary>
    public ProposalState State { get; set; }

    /// <summary>Quando è nata.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Quando è cambiata l'ultima volta.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Il risultato dell'eval.</summary>
    public EvalResult? Eval { get; set; }

    /// <summary>I campioni della shadow mode.</summary>
    public List<ShadowSample> Shadow { get; set; } = [];

    /// <summary>Quando è entrata in shadow.</summary>
    public DateTimeOffset? ShadowStartedAt { get; set; }

    /// <summary>Il CEO ha confermato anche l'aumento di privilegi.</summary>
    public bool PrivilegesConfirmed { get; set; }

    /// <summary>Quando è stata rilasciata.</summary>
    public DateTimeOffset? RolledOutAt { get; set; }

    /// <summary>I KPI dell'agente nei sette giorni prima del rilascio.</summary>
    public KpiSnapshot? Baseline { get; set; }

    /// <summary>Perché è stata chiusa (scartata, respinta, annullata).</summary>
    public string? ClosedReason { get; set; }

    /// <summary>Vero se la proposta dà più potere all'agente.</summary>
    [JsonIgnore]
    public bool IncreasesPrivileges => Patch?.IncreasesPrivileges == true;
}

/// <summary>Una proposta prima di entrare nella pipeline.</summary>
/// <param name="Cycle">Il ciclo.</param>
/// <param name="Tenant">Il tenant.</param>
/// <param name="Agent">L'agente.</param>
/// <param name="Title">Titolo.</param>
/// <param name="Rationale">Motivazione.</param>
/// <param name="Evidence">Prove.</param>
/// <param name="Operations">Le operazioni di patch (vuote per un rapporto).</param>
/// <param name="ReportText">Il testo del rapporto.</param>
public sealed record ProposalDraft(string Cycle, string Tenant, string Agent, string Title, string Rationale, IReadOnlyList<Evidence> Evidence, IReadOnlyList<PatchOp> Operations, string? ReportText = null);

/// <summary>Calcola i KPI di un agente dall'audit.</summary>
public static class KpiCalculator
{
    /// <summary>I KPI dell'agente negli eventi dati (già filtrati per tenant e finestra).</summary>
    /// <param name="events">Gli eventi.</param>
    /// <param name="agentId">L'agente.</param>
    public static KpiSnapshot Compute(IEnumerable<RecordedAuditEvent> events, string agentId)
    {
        var actor = "agent:" + agentId;
        int tasks = 0, failed = 0, decided = 0, first = 0;
        long tokens = 0;
        var categories = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var r in events)
        {
            var e = r.Event;
            switch (e.Type)
            {
                case AuditEventTypes.TaskCompleted when e.Actor == actor:
                    tasks++;
                    break;
                case AuditEventTypes.TaskFailed when e.Actor == actor:
                    tasks++;
                    failed++;
                    break;
                case AuditEventTypes.AgentRun when e.Actor == actor && e.Usage is { } u:
                    tokens += u.InputTokens + u.OutputTokens + u.CacheCreationTokens;
                    break;
                case AuditEventTypes.ToolBlocked when e.Actor == actor:
                    categories.Add(e.Data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("capability", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : e.SubjectId);
                    break;
                case AuditEventTypes.ApprovalGranted or AuditEventTypes.ApprovalModified or AuditEventTypes.ApprovalDenied when AgentOf(e) == agentId:
                    decided++;
                    if (e.Type == AuditEventTypes.ApprovalGranted)
                        first++;
                    break;
            }
        }
        return new KpiSnapshot(tasks, failed, decided, first, tokens, [.. categories]);
    }

    /// <summary>L'agente a cui si riferisce un evento di approvazione.</summary>
    internal static string? AgentOf(WorkforceAuditEvent e) =>
        e.Data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("agente", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;

    /// <summary>La capability di un evento di approvazione.</summary>
    internal static string? CapabilityOf(WorkforceAuditEvent e) =>
        e.Data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("capability", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;

    /// <summary>Le regressioni di <paramref name="after"/> rispetto a <paramref name="before"/> oltre le soglie di doc 11 §2.3 (con campioni minimi: senza dati non si decide).</summary>
    public static IReadOnlyList<string> Regressions(KpiSnapshot before, KpiSnapshot after, int minSamples = 5)
    {
        var reasons = new List<string>();
        if (before.FirstPassRate is { } b && after.FirstPassRate is { } a && before.ApprovalsDecided >= minSamples && after.ApprovalsDecided >= minSamples && a < b * 0.85)
            reasons.Add($"approvazioni al primo colpo {Pct(b)} → {Pct(a)} (soglia −15%)");
        if (after.Tasks >= minSamples && after.FailRate is { } fa && before.Tasks >= minSamples && before.FailRate is { } fb && fa > Math.Max(fb * 1.5, fb + 0.05))
            reasons.Add($"task falliti {Pct(fb)} → {Pct(fa)} (soglia +50%)");
        var newCategories = after.ViolationCategories.Except(before.ViolationCategories, StringComparer.Ordinal).ToList();
        if (newCategories.Count > 0)
            reasons.Add("nuove azioni bloccate: " + string.Join(", ", newCategories));
        return reasons;
    }

    private static string Pct(double v) => (v * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
}
