using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Registry;

namespace GECO.Omni.Workforce.Orchestration;

/// <summary>
/// Il lato control plane dei tool dei reparti di sviluppo (ADR-017). Qui la Definition of Done e i gate non sono richieste a un agente ma <b>controlli del codice</b>:
/// le verifiche le esegue il servizio, i verdetti li può dare solo il ruolo che il reparto ha designato (e valgono per un commit preciso), il merge lo esegue il servizio
/// con la DoD soddisfatta e un'approvazione del CEO consumata una volta sola.
/// </summary>
public sealed class DevelopmentService
{
    /// <summary>Il tool che esegue il merge (l'approvazione è legata ai suoi argomenti).</summary>
    public const string MergeTool = BusToolDefinitions.Prefix + "request_merge";

    /// <summary>La capability del merge.</summary>
    public const string MergeCapability = "repo.merge";

    private static readonly Dictionary<string, string> VerdictRoles = new(StringComparer.Ordinal)
    {
        ["tech"] = "techlead", ["security"] = "security", ["acceptance"] = "testdesigner", ["context"] = "knowledge",
    };

    private readonly TenantStore _tenants;
    private readonly IWorkItemStore _store;
    private readonly IGitOps _git;
    private readonly IVerificationRunner _runner;
    private readonly IAgentRegistry _agents;
    private readonly IApprovalStore _approvals;
    private readonly IWorkforceAudit _audit;
    private readonly TimeProvider _time;
    private readonly TimeSpan _commandTimeout;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _verifyGates = new(StringComparer.Ordinal);

    /// <summary>Compone il servizio.</summary>
    public DevelopmentService(TenantStore tenants, IWorkItemStore store, IGitOps git, IVerificationRunner runner, IAgentRegistry agents, IApprovalStore approvals, IWorkforceAudit audit,
        TimeProvider? time = null, TimeSpan? commandTimeout = null)
    {
        _tenants = tenants ?? throw new ArgumentNullException(nameof(tenants));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _git = git ?? throw new ArgumentNullException(nameof(git));
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _agents = agents ?? throw new ArgumentNullException(nameof(agents));
        _approvals = approvals ?? throw new ArgumentNullException(nameof(approvals));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _time = time ?? TimeProvider.System;
        _commandTimeout = commandTimeout ?? TimeSpan.FromMinutes(15);
    }

    /// <summary>Elenca i work item del reparto.</summary>
    public async Task<BusToolResult> ListAsync(AgentSession s, CancellationToken ct)
    {
        var (tenant, error) = Department(s);
        if (tenant is null)
            return Fail(error!);
        var items = await _store.ListAsync(tenant.Id, ct).ConfigureAwait(false);
        var sb = new StringBuilder($"Reparto «{tenant.Nome}» ({tenant.Status}): {items.Count} work item.");
        foreach (var item in items.Take(30))
        {
            var dod = await EvaluateAsync(tenant, item, ct).ConfigureAwait(false);
            sb.Append($"\n- {item.Id} [{item.State}] {item.Title} — sviluppatore {item.Author}, ramo {item.Branch ?? "(nessuno)"}, DoD {(dod.Satisfied ? "soddisfatta" : $"{dod.Unmet.Count()} controlli mancanti")}");
        }
        return Ok(sb.ToString());
    }

    /// <summary>Apre un work item (solo il Project Manager, solo in un reparto operativo).</summary>
    public async Task<BusToolResult> OpenAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var (tenant, error) = Department(s);
        if (tenant is null)
            return Fail(error!);
        if (RoleOf(tenant, s.Identity.AgentId) != "pm")
            return await DeniedAsync(s, "open_work_item", "Solo il Project Manager apre i work item.", ct).ConfigureAwait(false);
        if (tenant.Status != TenantStatus.Operational)
            return Fail($"Il reparto non è operativo (è «{tenant.Status}»): finché il CEO non dà il via non entra lavoro.");

        var author = Str(a, "sviluppatore")!;
        if (RoleOf(tenant, author) != "dev")
            return Fail($"'{author}' non è uno sviluppatore di questo reparto.");
        var criteria = a.GetProperty("criteri").EnumerateArray().Select(x => x.GetString()!).ToList();
        var item = new WorkItem("wi-" + Guid.NewGuid().ToString("N")[..8], tenant.Id, Str(a, "titolo")!, criteria, Str(a, "priorita") ?? "media", author, s.Identity.AgentId,
            tenant.Repositories[0].Id, _time.GetUtcNow());
        await _store.CreateAsync(item, ct).ConfigureAwait(false);
        await AuditAsync(s, "work.opened", item.Id, new { titolo = item.Title, sviluppatore = author, criteri = criteria.Count }, "ok", ct).ConfigureAwait(false);
        return Ok($"Work item {item.Id} aperto: «{item.Title}», sviluppatore {author}. Delega il lavoro con delegate_task (ai tuoi riporti) indicando l'id e i criteri.");
    }

    /// <summary>Registra un verdetto di un ruolo designato.</summary>
    public async Task<BusToolResult> VerdictAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var (tenant, error) = Department(s);
        if (tenant is null)
            return Fail(error!);
        var kind = Str(a, "tipo")!;
        if (RoleOf(tenant, s.Identity.AgentId) != VerdictRoles[kind])
            return await DeniedAsync(s, "record_verdict", $"Il verdetto «{kind}» spetta al ruolo {VerdictRoles[kind]} del reparto.", ct).ConfigureAwait(false);
        var record = _agents.Find(s.Identity.TenantId, s.Identity.AgentId);
        if (record is null || !record.Allowed.Contains("work.verdict." + kind, StringComparer.Ordinal))
            return await DeniedAsync(s, "record_verdict", "Non hai la capability per questo verdetto.", ct).ConfigureAwait(false);

        var item = await _store.GetAsync(tenant.Id, Str(a, "work_item")!, ct).ConfigureAwait(false);
        if (item is null || item.State != WorkItemState.Open)
            return Fail("Work item sconosciuto o non più aperto.");
        var repo = tenant.Repositories.First(r => r.Id == item.Repository);
        var branch = kind == "acceptance" ? Str(a, "ramo") : item.Branch;
        if (branch is null)
            return Fail(kind == "acceptance" ? "Indica il ramo dei test di accettazione (campo ramo)." : "Il work item non ha ancora un ramo: serve prima una verifica del Test Runner.");
        var sha = await _git.HeadAsync(repo.Path, branch, ct).ConfigureAwait(false);
        if (sha is null)
            return Fail($"Il ramo '{branch}' non esiste.");

        var findings = a.TryGetProperty("finding", out var f) && f.ValueKind == JsonValueKind.Array
            ? f.EnumerateArray().Select(x => new Finding(Str(x, "gravita")!, Str(x, "testo")!)).ToList()
            : [];
        var tech = kind == "tech";
        var verdict = new Verdict(item.Id, kind, s.Identity.AgentId, Str(a, "esito") == "approved", Str(a, "note")!, findings, sha,
            tech && Bool(a, "dipendenze_nuove"), tech && Bool(a, "dipendenze_approvate"), tech && Bool(a, "cambia_architettura"), _time.GetUtcNow());
        await _store.AddVerdictAsync(tenant.Id, verdict, ct).ConfigureAwait(false);
        await AuditAsync(s, "work.verdict", item.Id, new { tipo = kind, approvato = verdict.Approved, sha = sha[..8], finding = findings.Count }, verdict.Approved ? "ok" : "rejected", ct).ConfigureAwait(false);
        return Ok($"Verdetto «{kind}» registrato ({(verdict.Approved ? "approvato" : "respinto")}) per il commit {sha[..8]}. Se il ramo cambia, il verdetto va rifatto.");
    }

    /// <summary>Esegue una verifica (solo il Test Runner): il codice esegue i comandi del reparto.</summary>
    public async Task<BusToolResult> VerifyAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var (tenant, error) = Department(s);
        if (tenant is null)
            return Fail(error!);
        if (RoleOf(tenant, s.Identity.AgentId) != "testrunner")
            return await DeniedAsync(s, "run_verification", "Solo il Test Runner chiede le verifiche.", ct).ConfigureAwait(false);
        var repo = tenant.Repositories[0];
        var baseline = Bool(a, "baseline");
        var workItemId = Str(a, "work_item");
        if (baseline == (workItemId is not null))
            return Fail("Indica o baseline: true, oppure work_item (con ramo).");

        var gate = _verifyGates.GetOrAdd(tenant.Id, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false))
            return Fail("Un'altra verifica di questo reparto è in corso: riprova fra poco.");
        try
        {
            if (baseline)
            {
                if (tenant.Status is TenantStatus.Created)
                    return Fail("Il reparto non è ancora in onboarding.");
                var report = await RunAsync(repo, repo.BaseBranch, null, false, ct).ConfigureAwait(false);
                if (report.Report is null)
                    return Fail(report.Error!);
                var record = ToRecord(tenant.Id, null, repo, repo.BaseBranch, null, report.Report, s.Identity.AgentId, true);
                await _store.AddVerificationAsync(record, ct).ConfigureAwait(false);
                await AuditAsync(s, "work.baseline", repo.Id, new { sha = record.Sha[..8], test = record.Tests.Count, rossi = record.Tests.Count(t => t.Outcome == "failed"), build = record.BuildOk }, "ok", ct).ConfigureAwait(false);
                return Ok($"Baseline di «{repo.BaseBranch}» ({record.Sha[..8]}): build {Flag(record.BuildOk)}, {record.Tests.Count(t => t.Outcome == "passed")} test verdi, {record.Tests.Count(t => t.Outcome == "failed")} rossi, "
                    + $"{record.Tests.Count(t => t.Outcome == "skipped")} saltati. Sarà il riferimento per le regressioni.");
            }

            var item = await _store.GetAsync(tenant.Id, workItemId!, ct).ConfigureAwait(false);
            if (item is null || item.State != WorkItemState.Open)
                return Fail("Work item sconosciuto o non più aperto.");
            if (tenant.Status != TenantStatus.Operational)
                return Fail("Il reparto non è operativo.");
            var branch = Str(a, "ramo");
            if (branch is null)
                return Fail("Indica il ramo dello sviluppatore (campo ramo).");
            if (branch == repo.BaseBranch)
                return Fail("Il ramo base non è un ramo di lavoro.");
            var acceptanceRef = Str(a, "ramo_accettazione");
            if (acceptanceRef is not null && (acceptanceRef == branch || acceptanceRef == repo.BaseBranch))
                return Fail("Il ramo di accettazione è diverso dal ramo di lavoro e dal ramo base.");
            if (await _git.HeadAsync(repo.Path, branch, ct).ConfigureAwait(false) is null)
                return Fail($"Il ramo '{branch}' non esiste.");
            if (string.IsNullOrWhiteSpace(await _git.DiffStatAsync(repo.Path, repo.BaseBranch, branch, ct).ConfigureAwait(false)))
                return Fail("Il ramo non ha modifiche rispetto al ramo base.");

            var run = await RunAsync(repo, branch, acceptanceRef, tenant.CoverageMinimum > 0, ct).ConfigureAwait(false);
            if (run.Report is null)
                return Fail(run.Error!);
            var rec = ToRecord(tenant.Id, item.Id, repo, branch, acceptanceRef, run.Report, s.Identity.AgentId, false);
            await _store.AddVerificationAsync(rec, ct).ConfigureAwait(false);
            await _store.UpdateAsync(item with { Branch = branch }, ct).ConfigureAwait(false);
            await AuditAsync(s, "work.verified", item.Id, new { ramo = branch, sha = rec.Sha[..8], build = rec.BuildOk, test_rossi = rec.Tests.Count(t => t.Outcome == "failed"), accettazione = rec.AcceptanceOk, copertura = rec.CoveragePercent }, "ok", ct).ConfigureAwait(false);

            var updated = item with { Branch = branch };
            var dod = await EvaluateAsync(tenant, updated, ct).ConfigureAwait(false);
            var sb = new StringBuilder($"Verifica di {branch} ({rec.Sha[..8]}): build {Flag(rec.BuildOk)}, {rec.Tests.Count(t => t.Outcome == "passed")} test verdi, {rec.Tests.Count(t => t.Outcome == "failed")} rossi");
            if (rec.AcceptanceOk is not null)
                sb.Append($", accettazione {Flag(rec.AcceptanceOk)}");
            if (rec.CoveragePercent is { } cov)
                sb.Append($", copertura righe modificate {cov.ToString("0.#", CultureInfo.InvariantCulture)}%");
            sb.Append('.');
            if (!string.IsNullOrWhiteSpace(rec.LogTail))
                sb.Append("\nUltime righe dei comandi falliti:\n").Append(rec.LogTail);
            sb.Append("\nDefinition of Done: ").Append(dod.Satisfied ? "soddisfatta." : "mancano " + string.Join("; ", dod.Unmet.Select(c => c.Name)) + ".");
            return Ok(sb.ToString());
        }
        finally { gate.Release(); }
    }

    /// <summary>Controlla la DoD e prepara il riepilogo per il CEO (solo il Project Manager).</summary>
    public async Task<BusToolResult> PrepareMergeAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var (tenant, error) = Department(s);
        if (tenant is null)
            return Fail(error!);
        if (RoleOf(tenant, s.Identity.AgentId) != "pm")
            return await DeniedAsync(s, "prepare_merge", "Solo il Project Manager prepara il merge.", ct).ConfigureAwait(false);
        var item = await _store.GetAsync(tenant.Id, Str(a, "work_item")!, ct).ConfigureAwait(false);
        if (item is null || item.State != WorkItemState.Open)
            return Fail("Work item sconosciuto o non più aperto.");

        var dod = await EvaluateAsync(tenant, item, ct).ConfigureAwait(false);
        if (!dod.Satisfied)
            return Fail("La Definition of Done non è soddisfatta:\n" + string.Join("\n", dod.Checks.Select(c => $"{(c.Met ? "✅" : "❌")} {c.Name}: {c.Detail}")));

        var repo = tenant.Repositories.First(r => r.Id == item.Repository);
        var v = (await _store.LatestVerificationAsync(tenant.Id, item.Id, ct).ConfigureAwait(false))!;
        var verdicts = await _store.VerdictsAsync(tenant.Id, item.Id, ct).ConfigureAwait(false);
        var stat = await _git.DiffStatAsync(repo.Path, repo.BaseBranch, item.Branch!, ct).ConfigureAwait(false);
        var sb = new StringBuilder($"Merge di «{item.Title}» ({item.Id}) su {repo.BaseBranch}\nRamo {item.Branch} @ {v.Sha[..8]}, sviluppatore {item.Author}.\n");
        sb.Append("Criteri: ").AppendJoin(" · ", item.Criteria).Append('\n');
        sb.Append($"Verifiche eseguite dal control plane: build {Flag(v.BuildOk)}, {v.Tests.Count(t => t.Outcome == "passed")} test verdi, {v.Tests.Count(t => t.Outcome == "failed")} rossi (già in baseline)");
        if (v.CoveragePercent is { } cov)
            sb.Append($", copertura righe modificate {cov.ToString("0.#", CultureInfo.InvariantCulture)}%");
        sb.Append('\n');
        foreach (var kind in new[] { "tech", "security", "acceptance", "context" })
            if (verdicts.LastOrDefault(x => x.Kind == kind) is { } verdict)
                sb.Append($"Verdetto {kind}: {verdict.Agent} — {(verdict.Approved ? "approvato" : "respinto")}\n");
        sb.Append("Diff:\n").Append(stat);
        sb.Append($"\n\nPer procedere: request_approval con tool {MergeTool}, args {{\"work_item\":\"{item.Id}\"}} e come anteprima questo riepilogo; dopo il ✅ chiama request_merge con gli stessi argomenti.");
        return Ok(sb.ToString());
    }

    /// <summary>Controllo fatto prima di chiedere l'approvazione al CEO: non gli si chiede un merge che il codice rifiuterebbe.</summary>
    /// <returns>Il motivo del rifiuto, o null.</returns>
    public async Task<string?> PrecheckMergeAsync(AgentSession s, JsonElement args, CancellationToken ct)
    {
        var (tenant, error) = Department(s);
        if (tenant is null)
            return error;
        if (RoleOf(tenant, s.Identity.AgentId) != "pm")
            return "Solo il Project Manager chiede il merge.";
        var item = args.ValueKind == JsonValueKind.Object ? await _store.GetAsync(tenant.Id, Str(args, "work_item") ?? string.Empty, ct).ConfigureAwait(false) : null;
        if (item is null || item.State != WorkItemState.Open)
            return "Work item sconosciuto o non più aperto.";
        var dod = await EvaluateAsync(tenant, item, ct).ConfigureAwait(false);
        return dod.Satisfied ? null : "La Definition of Done non è soddisfatta, quindi non c'è nulla da approvare: " + string.Join("; ", dod.Unmet.Select(c => c.Name + " — " + c.Detail));
    }

    /// <summary>Esegue il merge: DoD soddisfatta, approvazione del CEO consumata, merge eseguito dal codice.</summary>
    public async Task<(BusToolResult Result, string? Notify)> MergeAsync(AgentSession s, JsonElement a, CancellationToken ct)
    {
        var (tenant, error) = Department(s);
        if (tenant is null)
            return (Fail(error!), null);
        if (RoleOf(tenant, s.Identity.AgentId) != "pm")
            return (await DeniedAsync(s, "request_merge", "Solo il Project Manager chiede il merge.", ct).ConfigureAwait(false), null);
        var record = _agents.Find(s.Identity.TenantId, s.Identity.AgentId);
        if (record is null || !record.RequiresApproval.Contains(MergeCapability, StringComparer.Ordinal))
            return (Fail("Non sei autorizzato a chiedere merge."), null);
        var item = await _store.GetAsync(tenant.Id, Str(a, "work_item")!, ct).ConfigureAwait(false);
        if (item is null || item.State != WorkItemState.Open)
            return (Fail("Work item sconosciuto o non più aperto."), null);

        var dod = await EvaluateAsync(tenant, item, ct).ConfigureAwait(false);
        if (!dod.Satisfied)
            return (Fail("La Definition of Done non è (più) soddisfatta: " + string.Join("; ", dod.Unmet.Select(c => c.Name + " — " + c.Detail))), null);

        var approval = await _approvals.TryConsumeAsync(s.Identity, MergeCapability, MergeTool, ToolCallHasher.Hash(a), _time.GetUtcNow(), ct).ConfigureAwait(false);
        if (approval is null)
            return (Fail("Il merge richiede l'approvazione del CEO: usa request_approval con questi stessi argomenti e riprova solo dopo l'esito."), null);

        var repo = tenant.Repositories.First(r => r.Id == item.Repository);
        var v = (await _store.LatestVerificationAsync(tenant.Id, item.Id, ct).ConfigureAwait(false))!;
        var branches = new List<string>();
        if (v.AcceptanceRef is not null)
            branches.Add(v.AcceptanceRef);
        branches.Add(item.Branch!);
        MergeOutcome outcome;
        try
        {
            outcome = await _git.MergeAsync(repo.Path, repo.BaseBranch, branches, $"Merge {item.Id}: {item.Title}", $"workforce/merge-{item.Id}", ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            outcome = new MergeOutcome(false, null, "Errore eseguendo git: " + ex.Message);
        }

        if (!outcome.Ok)
        {
            await AuditAsync(s, "work.merge_failed", item.Id, new { messaggio = outcome.Message, commit = outcome.Commit?[..8], approvazione = approval.Id }, "failed", ct).ConfigureAwait(false);
            return (Fail($"Merge non completato: {outcome.Message}"), $"⚠️ Merge di «{item.Title}» non completato: {outcome.Message}");
        }
        await _store.UpdateAsync(item with { State = WorkItemState.Merged, MergeCommit = outcome.Commit }, ct).ConfigureAwait(false);
        await AuditAsync(s, "work.merged", item.Id, new { ramo_base = repo.BaseBranch, commit = outcome.Commit?[..8], approvazione = approval.Id }, "ok", ct).ConfigureAwait(false);
        return (Ok(outcome.Message), $"✅ «{item.Title}» ({item.Id}) unito su {repo.BaseBranch}.");
    }

    /// <summary>Valuta la Definition of Done di un work item sull'evidenza di oggi.</summary>
    public async Task<DodResult> EvaluateAsync(TenantDefinition tenant, WorkItem item, CancellationToken ct = default)
    {
        var repo = tenant.Repositories.First(r => r.Id == item.Repository);
        string? head = null;
        string diff = string.Empty;
        if (item.Branch is not null)
        {
            head = await _git.HeadAsync(repo.Path, item.Branch, ct).ConfigureAwait(false);
            if (head is not null)
                diff = await _git.DiffAsync(repo.Path, repo.BaseBranch, item.Branch, ct).ConfigureAwait(false);
        }
        var verification = await _store.LatestVerificationAsync(tenant.Id, item.Id, ct).ConfigureAwait(false);
        var acceptanceHead = verification?.AcceptanceRef is null ? null : await _git.HeadAsync(repo.Path, verification.AcceptanceRef, ct).ConfigureAwait(false);
        var baseline = await _store.BaselineAsync(tenant.Id, repo.Id, ct).ConfigureAwait(false);
        var verdicts = await _store.VerdictsAsync(tenant.Id, item.Id, ct).ConfigureAwait(false);
        return DefinitionOfDone.Evaluate(new DodInput(item, head, acceptanceHead, verification, baseline, verdicts, tenant.Roles, tenant.CoverageMinimum, !string.IsNullOrWhiteSpace(repo.AcceptanceCommand), diff));
    }

    private async Task<(VerificationReport? Report, string? Error)> RunAsync(RepositoryDefinition repo, string branch, string? acceptanceRef, bool coverage, CancellationToken ct)
    {
        try
        {
            return (await _runner.RunAsync(new VerificationRequest(repo, branch, acceptanceRef, _commandTimeout, coverage), ct).ConfigureAwait(false), null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            return (null, "La verifica non è partita: " + ex.Message);
        }
    }

    private VerificationRecord ToRecord(string tenant, string? workItem, RepositoryDefinition repo, string branch, string? acceptanceRef, VerificationReport r, string by, bool baseline) =>
        new("ver-" + Guid.NewGuid().ToString("N")[..10], tenant, workItem, repo.Id, branch, r.Sha, acceptanceRef, r.AcceptanceSha, by, _time.GetUtcNow(),
            r.BuildOk, r.Tests, r.AcceptanceOk, r.CoveragePercent, r.LogTail, baseline);

    private (TenantDefinition? Tenant, string? Error) Department(AgentSession s)
    {
        var tenant = _tenants.Find(s.Identity.TenantId);
        if (tenant is null)
            return (null, "Questo tenant non ha un reparto di sviluppo.");
        if (tenant.Kind == TenantKind.Client)
            return (null, "I reparti cliente richiedono l'esecuzione come utente dedicato (ADR-013 §6), non ancora disponibile: nessuna verifica o merge parte.");
        return (tenant, null);
    }

    private static string? RoleOf(TenantDefinition tenant, string agentId)
    {
        var key = tenant.Roles.FirstOrDefault(kv => kv.Value == agentId).Key;
        return key is null ? null : key.StartsWith("dev", StringComparison.Ordinal) ? "dev" : key;
    }

    private async Task<BusToolResult> DeniedAsync(AgentSession s, string tool, string reason, CancellationToken ct)
    {
        await AuditAsync(s, "work.denied", tool, new { motivo = reason }, "denied", ct).ConfigureAwait(false);
        return Fail(reason);
    }

    private async Task AuditAsync(AgentSession s, string type, string subject, object data, string outcome, CancellationToken ct) =>
        await _audit.AppendAsync(new WorkforceAuditEvent(s.Identity.TenantId, "agent:" + s.Identity.AgentId, type, "work", subject, s.TraceId, s.SpanId, JsonSerializer.SerializeToElement(data), null, null, outcome), ct).ConfigureAwait(false);

    private static string Flag(bool? value) => value switch { true => "verde", false => "rossa", _ => "non prevista" };

    private static string? Str(JsonElement a, string name) =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement a, string name) =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static BusToolResult Ok(string text) => new(true, text);

    private static BusToolResult Fail(string text) => new(false, text);
}
