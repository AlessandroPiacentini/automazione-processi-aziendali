using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GECO.Omni.Workforce.Domain;

namespace GECO.Omni.Workforce.Registry;

/// <summary>Chi chiede un cambio dell'organizzazione. Solo il CEO può cambiarla (ORG-7): l'identità la stabilisce il sistema, mai l'agente.</summary>
public enum LifecycleActorKind
{
    /// <summary>Un agente: nessun potere sull'organizzazione (ORG-6, ORG-7).</summary>
    Agent = 0,

    /// <summary>Il sistema (un componente): nemmeno lui cambia l'organizzazione da solo.</summary>
    System,

    /// <summary>Il CEO, con un suo comando diretto (Telegram).</summary>
    Ceo,

    /// <summary>Il CEO, attraverso un'approvazione concessa e consumata (l'assunzione proposta da HR).</summary>
    CeoApproval,
}

/// <summary>L'autore di un cambio.</summary>
/// <param name="Kind">Tipo.</param>
/// <param name="Id">Id dell'agente o del componente.</param>
/// <param name="ApprovalId">L'approvazione del CEO, per <see cref="LifecycleActorKind.CeoApproval"/>.</param>
public sealed record LifecycleActor(LifecycleActorKind Kind, string? Id = null, string? ApprovalId = null)
{
    /// <summary>Un comando diretto del CEO.</summary>
    public static LifecycleActor Ceo { get; } = new(LifecycleActorKind.Ceo);

    /// <summary>Il CEO tramite l'approvazione indicata.</summary>
    public static LifecycleActor CeoApproved(string approvalId) => new(LifecycleActorKind.CeoApproval, null, approvalId);

    /// <summary>Un agente (che non ha il potere di cambiare nulla).</summary>
    public static LifecycleActor Agent(string id) => new(LifecycleActorKind.Agent, id);

    /// <summary>Vero se il CEO ha deciso (direttamente o con un'approvazione).</summary>
    public bool IsCeo => Kind is LifecycleActorKind.Ceo or LifecycleActorKind.CeoApproval;
}

/// <summary>Esito di un cambio.</summary>
/// <param name="Ok">Riuscito.</param>
/// <param name="Message">Cosa è successo (o perché no), in italiano.</param>
/// <param name="Errors">Gli errori di validazione, se ce ne sono.</param>
public sealed record LifecycleResult(bool Ok, string Message, IReadOnlyList<string> Errors)
{
    /// <summary>Riuscito.</summary>
    public static LifecycleResult Success(string message) => new(true, message, []);

    /// <summary>Rifiutato per un motivo solo.</summary>
    public static LifecycleResult Refused(string message) => new(false, message, [message]);

    /// <summary>Rifiutato con tutti gli errori trovati.</summary>
    public static LifecycleResult Invalid(IReadOnlyList<string> errors) => new(false, "La proposta non è valida:\n- " + string.Join("\n- ", errors), errors);
}

/// <summary>La lettera d'assunzione (doc 05): ciò che il CEO legge prima di dire ✅.</summary>
public sealed record HiringLetter(string AgentId, string Tenant, string Name, string Level, string? ReportsTo, string Mansione, IReadOnlyList<string> Allowed,
    IReadOnlyList<string> NeedsApproval, long TokenBudget, string Model, string ParentBudgetLeft, IReadOnlyList<string> Warnings)
{
    /// <summary>La lettera come testo per il CEO.</summary>
    public string Render()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Assunzione: {Name} (`{AgentId}`, tenant {Tenant})");
        sb.AppendLine($"• Livello: {Level}{(ReportsTo is null ? string.Empty : ", riporta a " + ReportsTo)}");
        sb.AppendLine($"• Mansione: {Mansione.Trim()}");
        sb.AppendLine($"• Può fare da solo: {(Allowed.Count == 0 ? "niente (solo comunicare con te)" : string.Join(", ", Allowed))}");
        sb.AppendLine($"• Solo con il tuo ✅: {(NeedsApproval.Count == 0 ? "—" : string.Join(", ", NeedsApproval))}");
        sb.AppendLine($"• Budget: {TokenBudget:N0} token/giorno · modello {Model} · {ParentBudgetLeft}");
        sb.AppendLine("• Parte in PROVA: ogni azione di rischio medio o più alto chiede il tuo ✅ finché non lo attivi con /attiva.");
        foreach (var w in Warnings)
            sb.AppendLine($"⚠ {w}");
        return sb.ToString().TrimEnd();
    }
}

/// <summary>
/// Il ciclo di vita degli agenti (doc 04 §5, doc 05, ORG-6/ORG-7): assunzioni e cambi di stato, applicati dal <b>codice</b>. Un agente può solo <i>proporre</i>; chi cambia l'organizzazione
/// è sempre il CEO, direttamente (<see cref="LifecycleActor.Ceo"/>) o con un'approvazione consumata (<see cref="LifecycleActor.CeoApproved"/>). Ogni proposta è validata da <see cref="OrgValidator"/>
/// <b>insieme a tutta l'organizzazione</b> (ORG-4: permessi del figlio contenuti in quelli del padre; ORG-5: budget dei figli entro quello del padre; id, responsabile e tenant esistenti)
/// prima che qualcosa venga scritto; un nuovo agente nasce sempre in prova, mai attivo. I manifest in git non si modificano: gli agenti assunti stanno in una cartella
/// di dati (<c>org/agents</c>) e i cambi di stato in <c>org/states.json</c>; così il repository resta la base e il CEO può sempre vedere e annullare tutto.
/// </summary>
public sealed class AgentLifecycle
{
    private static readonly Regex StateLine = new(@"(?m)^stato:\s*\S+[ \t]*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Dictionary<AgentState, string> StateNames = new()
    {
        [AgentState.Draft] = "bozza",
        [AgentState.Probation] = "prova",
        [AgentState.Active] = "attivo",
        [AgentState.Suspended] = "sospeso",
        [AgentState.Retired] = "licenziato",
    };

    private readonly ManifestRegistry _registry;
    private readonly CapabilityCatalog _catalog;
    private readonly string _overlay;
    private readonly IWorkforceAudit _audit;
    private readonly TimeProvider _time;
    private readonly IReadOnlyList<AgentManifest> _baseManifests;
    private readonly Dictionary<(string, string), AgentManifest> _hired = [];
    private readonly Dictionary<string, string> _states = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TenantStore _tenants;
    private readonly List<AppliedPatch> _patches = [];

    /// <summary>Crea il servizio sull'organizzazione di base (quella in git) e la cartella dei dati.</summary>
    public AgentLifecycle(ManifestRegistry registry, CapabilityCatalog catalog, string overlayDirectory, IWorkforceAudit audit, TimeProvider? time = null)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        ArgumentException.ThrowIfNullOrWhiteSpace(overlayDirectory);
        _overlay = Path.GetFullPath(overlayDirectory);
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _time = time ?? TimeProvider.System;
        _baseManifests = [.. registry.Manifests];
        _tenants = new TenantStore(Path.Combine(_overlay, "tenants"));
    }

    /// <summary>I reparti creati dal CEO.</summary>
    public TenantStore Tenants => _tenants;

    /// <summary>La cartella dove il CEO scrive le richieste di nuovi reparti (<c>&lt;id&gt;.json</c>).</summary>
    public string RequestsDirectory => Path.Combine(_overlay, "requests");

    private string StatesFile => Path.Combine(_overlay, "states.json");

    private string PatchesFile => Path.Combine(_overlay, "patches.json");

    private static readonly JsonSerializerOptions PatchJson = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    /// <summary>Le patch di self-improvement applicate e la loro storia (attive e annullate).</summary>
    public IReadOnlyList<AppliedPatch> Patches => _patches.ToArray();

    private string AgentsDirectory => Path.Combine(_overlay, "agents");

    /// <summary>
    /// Carica gli agenti assunti e i cambi di stato salvati, e porta il registro allo stato di oggi. Se i dati salvati non sono più coerenti con l'organizzazione (un manifest di base cambiato
    /// sotto di loro) lancia: meglio un avvio che si ferma con un messaggio che un organigramma sbagliato.
    /// </summary>
    /// <exception cref="OrganizationException">L'organizzazione risultante non è valida.</exception>
    public void Load()
    {
        _hired.Clear();
        _states.Clear();
        _patches.Clear();
        var errors = new List<string>();
        if (Directory.Exists(AgentsDirectory))
        {
            foreach (var file in Directory.GetFiles(AgentsDirectory, "*.agent.yaml", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                var parsed = AgentManifestParser.Parse(File.ReadAllText(file));
                if (!parsed.IsValid)
                    errors.AddRange(parsed.Errors.Select(e => $"{Path.GetFileName(file)}: {e}"));
                else if (!_hired.TryAdd((parsed.Manifest!.Tenant, parsed.Manifest.Id), parsed.Manifest))
                    errors.Add($"{Path.GetFileName(file)}: agente duplicato.");
            }
        }
        if (File.Exists(StatesFile))
        {
            try
            {
                foreach (var (key, value) in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(StatesFile)) ?? [])
                    _states[key] = value;
            }
            catch (JsonException ex)
            {
                errors.Add($"states.json non leggibile: {ex.Message}");
            }
        }

        if (File.Exists(PatchesFile))
        {
            try
            {
                _patches.AddRange(JsonSerializer.Deserialize<List<AppliedPatch>>(File.ReadAllText(PatchesFile), PatchJson) ?? []);
            }
            catch (JsonException ex)
            {
                errors.Add($"patches.json non leggibile: {ex.Message}");
            }
        }

        List<AgentManifest> all;
        try
        {
            all = Compose();
        }
        catch (OrganizationException ex)
        {
            errors.AddRange(ex.Errors);
            throw new OrganizationException(errors);
        }
        var validation = OrgValidator.Validate(all, _catalog);
        errors.AddRange(validation.Errors);
        errors.AddRange(TenantRuleErrors(all, _tenants.All()));
        if (errors.Count > 0)
            throw new OrganizationException(errors);
        _registry.Replace(all);
    }

    /// <summary>La lettera d'assunzione di una proposta, senza scrivere nulla (per l'anteprima al CEO). Gli errori sono quelli che HR deve correggere.</summary>
    public (HiringLetter? Letter, IReadOnlyList<string> Errors) Preview(string manifestYaml)
    {
        var (manifest, errors) = Check(manifestYaml);
        if (manifest is null)
            return (null, errors);
        var parent = manifest.RiportaA is null ? null : Compose().FirstOrDefault(m => m.Tenant == manifest.Tenant && m.Id == manifest.RiportaA);
        var left = parent is null ? "senza responsabile" : $"{parent.Budget.TokenGiorno - Compose().Where(m => m.Tenant == manifest.Tenant && m.RiportaA == parent.Id).Sum(m => m.Budget.TokenGiorno) - manifest.Budget.TokenGiorno:N0} token/giorno restano al responsabile ({parent.Id})";
        return (new HiringLetter(manifest.Id, manifest.Tenant, manifest.Nome, manifest.Livello, manifest.RiportaA, manifest.Mansione, manifest.Permessi.Consentiti, manifest.Permessi.Approvazione,
            manifest.Budget.TokenGiorno, manifest.Modello.Default, left, []), errors);
    }

    /// <summary>
    /// Assume l'agente proposto, in <b>prova</b>. Solo il CEO (direttamente o con un'approvazione consumata): chiunque altro è rifiutato e l'audit lo registra. La proposta deve passare
    /// <see cref="OrgValidator"/> con tutta l'organizzazione; non può dichiarare lo stato «attivo» (ORG-7), né creare un tenant, né rimpiazzare un agente esistente.
    /// </summary>
    public async Task<LifecycleResult> HireAsync(string manifestYaml, LifecycleActor actor, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!actor.IsCeo)
            return await DeniedAsync("hire", actor, null, ct).ConfigureAwait(false);

        var (manifest, errors) = Check(manifestYaml);
        if (manifest is null)
            return LifecycleResult.Invalid(errors);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // la validazione è stata fatta su una fotografia: la si rifà dentro il lock, sullo stato vero
            var (again, errorsAgain) = Check(manifestYaml);
            if (again is null)
                return LifecycleResult.Invalid(errorsAgain);

            var asProbation = new AgentManifestStateEditor(StateLine).WithState(manifestYaml, "prova");
            var file = Path.Combine(AgentsDirectory, again.Tenant, again.Id + ".agent.yaml");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, asProbation, new UTF8Encoding(false), ct).ConfigureAwait(false);
            var parsed = AgentManifestParser.Parse(asProbation);
            _hired[(again.Tenant, again.Id)] = parsed.Manifest!;
            _registry.Replace(Compose());
            await AuditAsync("org.hired", again.Tenant, again.Id, actor, new { stato = "prova", riporta_a = again.RiportaA, budget = again.Budget.TokenGiorno, approvazione = actor.ApprovalId }, ct).ConfigureAwait(false);
            return LifecycleResult.Success($"{again.Nome} ({again.Id}) è stato assunto in prova. Lo attivi con /attiva {again.Id}.");
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Cambia lo stato di un agente. Solo il CEO (ORG-7). Transizioni ammesse: prova→attivo, attivo→sospeso, sospeso→attivo, attivo→prova (retrocessione), e qualunque→licenziato; un agente
    /// con dei riporti non si licenzia finché ce ne sono (andrebbero orfani).
    /// </summary>
    public async Task<LifecycleResult> ChangeStateAsync(string tenant, string agentId, AgentState to, LifecycleActor actor, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!actor.IsCeo)
            return await DeniedAsync("state", actor, $"{tenant}/{agentId}", ct).ConfigureAwait(false);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var current = Compose().FirstOrDefault(m => m.Tenant == tenant && m.Id == agentId);
            if (current is null)
                return LifecycleResult.Refused($"Agente '{agentId}' sconosciuto.");
            var from = current.State;
            if (from == to)
                return LifecycleResult.Refused($"{agentId} è già {StateNames[to]}.");
            if (!IsAllowed(from, to))
                return LifecycleResult.Refused($"Da {StateNames[from]} a {StateNames[to]} non è un passaggio ammesso.");
            if (to == AgentState.Retired && Compose().Any(m => m.Tenant == tenant && m.RiportaA == agentId && m.State != AgentState.Retired))
                return LifecycleResult.Refused($"{agentId} ha dei riporti: spostali o licenziali prima.");

            _states[$"{tenant}/{agentId}"] = StateNames[to];
            var all = Compose();
            var validation = OrgValidator.Validate(all, _catalog);
            if (!validation.IsValid)
            {
                _states.Remove($"{tenant}/{agentId}");
                if (from != AgentState.Draft)
                    _states[$"{tenant}/{agentId}"] = StateNames[from];
                return LifecycleResult.Invalid(validation.Errors);
            }

            Directory.CreateDirectory(_overlay);
            await File.WriteAllTextAsync(StatesFile, JsonSerializer.Serialize(_states.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value), new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false), ct).ConfigureAwait(false);
            _registry.Replace(all);
            await AuditAsync("agent.state_changed", tenant, agentId, actor, new { da = StateNames[from], a = StateNames[to] }, ct).ConfigureAwait(false);
            return LifecycleResult.Success($"{agentId}: {StateNames[from]} → {StateNames[to]}.");
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// L'anteprima di un team (più agenti proposti insieme, in ordine: il responsabile prima dei riporti). Ogni manifest è validato sapendo di quelli che lo precedono, come avverrebbe assumendoli;
    /// niente viene scritto. Gli errori indicano quale manifest correggere.
    /// </summary>
    public async Task<(IReadOnlyList<HiringLetter> Letters, IReadOnlyList<string> Errors)> PreviewTeamAsync(IReadOnlyList<string> manifestYamls, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifestYamls);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        var added = new List<(string Tenant, string Id)>();
        try
        {
            var letters = new List<HiringLetter>();
            for (var i = 0; i < manifestYamls.Count; i++)
            {
                var (letter, errors) = Preview(manifestYamls[i]);
                if (letter is null)
                    return ([], [.. errors.Select(e => $"Agente {i + 1}: {e}")]);
                letters.Add(letter);
                var parsed = AgentManifestParser.Parse(new AgentManifestStateEditor(StateLine).WithState(manifestYamls[i], "prova"));
                _hired[(letter.Tenant, letter.AgentId)] = parsed.Manifest!;
                added.Add((letter.Tenant, letter.AgentId));
            }
            return (letters, []);
        }
        finally
        {
            foreach (var key in added)
                _hired.Remove(key);
            _gate.Release();
        }
    }

    /// <summary>
    /// Assume un team intero, in prova, o nessuno: se un agente non passa i controlli (con quelli già assunti in questo gruppo) tutto torna com'era. Solo il CEO (ORG-7).
    /// </summary>
    public async Task<LifecycleResult> HireTeamAsync(IReadOnlyList<string> manifestYamls, LifecycleActor actor, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifestYamls);
        ArgumentNullException.ThrowIfNull(actor);
        if (!actor.IsCeo)
            return await DeniedAsync("hire", actor, null, ct).ConfigureAwait(false);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        var written = new List<string>();
        var added = new List<(string Tenant, string Id)>();
        try
        {
            var hired = new List<AgentManifest>();
            for (var i = 0; i < manifestYamls.Count; i++)
            {
                var (manifest, errors) = Check(manifestYamls[i]);
                if (manifest is null)
                {
                    Rollback();
                    return LifecycleResult.Invalid([.. errors.Select(e => $"Agente {i + 1}: {e}")]);
                }
                var asProbation = new AgentManifestStateEditor(StateLine).WithState(manifestYamls[i], "prova");
                var file = Path.Combine(AgentsDirectory, manifest.Tenant, manifest.Id + ".agent.yaml");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await File.WriteAllTextAsync(file, asProbation, new UTF8Encoding(false), ct).ConfigureAwait(false);
                written.Add(file);
                _hired[(manifest.Tenant, manifest.Id)] = AgentManifestParser.Parse(asProbation).Manifest!;
                added.Add((manifest.Tenant, manifest.Id));
                hired.Add(manifest);
            }
            _registry.Replace(Compose());
            foreach (var m in hired)
                await AuditAsync("org.hired", m.Tenant, m.Id, actor, new { stato = "prova", riporta_a = m.RiportaA, budget = m.Budget.TokenGiorno, approvazione = actor.ApprovalId }, ct).ConfigureAwait(false);
            return LifecycleResult.Success($"Assunti in prova {hired.Count} agenti: {string.Join(", ", hired.Select(m => m.Id))}. Li attivi con /attiva <id>.");
        }
        finally { _gate.Release(); }

        void Rollback()
        {
            foreach (var key in added)
                _hired.Remove(key);
            foreach (var file in written)
                File.Delete(file);
        }
    }

    /// <summary>I controlli sui parametri di un reparto (gli stessi della creazione): l'anteprima li esegue prima di chiedere un'approvazione al CEO. Restituisce gli errori.</summary>
    public IReadOnlyList<string> ValidateDepartment(DepartmentParameters p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var errors = new List<string>();
        if (p.Kind == TenantKind.Client)
            errors.Add("I reparti cliente richiedono l'esecuzione dei processi come utente dedicato (ADR-013 §6), non ancora disponibile: crea un reparto interno (progetti GECO).");
        if (!TenantStore.IsValidId(p.TenantId))
            errors.Add("L'id del reparto è minuscolo, con cifre e trattini (massimo 40 caratteri).");
        if (p.Name.Trim().Length is < 3 or > 60)
            errors.Add("Il nome del reparto è lungo da 3 a 60 caratteri.");
        if (string.IsNullOrWhiteSpace(p.Stack) || p.Stack.Length > 300)
            errors.Add("Descrivi lo stack in al massimo 300 caratteri.");
        if (p.Developers is < 1 or > 5)
            errors.Add("Gli sviluppatori iniziali sono da 1 a 5.");
        if (p.DailyBudget is < 300_000 or > 20_000_000)
            errors.Add("Il budget del reparto è fra 300.000 e 20.000.000 token al giorno.");
        if (p.CoverageMinimum is < 0 or > 100)
            errors.Add("La copertura minima è una percentuale.");
        if (!Regex.IsMatch(p.Repository.Id, "^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)) || p.Repository.Id.Length > 30)
            errors.Add("L'id del repository è minuscolo con cifre e trattini.");
        if (!Regex.IsMatch(p.Repository.BaseBranch, "^[A-Za-z0-9_./-]{1,60}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
            errors.Add("Il ramo base non è valido.");
        if (!Directory.Exists(p.Repository.Path) || !(Directory.Exists(Path.Combine(p.Repository.Path, ".git")) || File.Exists(Path.Combine(p.Repository.Path, ".git"))))
            errors.Add($"'{p.Repository.Path}' non è un repository git.");
        if (_tenants.Find(p.TenantId) is not null || Compose().Any(m => m.Tenant == p.TenantId))
            errors.Add($"Il reparto '{p.TenantId}' esiste già.");
        if (MissingBaseBranch(p.Repository.Path, p.Repository.BaseBranch) is { } existing)
            errors.Add($"Il ramo base '{p.Repository.BaseBranch}' non esiste in quel repository. Rami disponibili: {existing}.");
        return errors;
    }

    /// <summary>Se il repository è git e il ramo base non esiste, l'elenco dei rami che esistono; altrimenti null (anche se git non è eseguibile: il controllo non deve bloccare).</summary>
    private static string? MissingBaseBranch(string repositoryPath, string baseBranch)
    {
        try
        {
            static (int Code, string Out) Git(string dir, params string[] args)
            {
                var info = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                foreach (var arg in args)
                    info.ArgumentList.Add(arg);
                using var process = System.Diagnostics.Process.Start(info)!;
                var output = process.StandardOutput.ReadToEnd();
                if (!process.WaitForExit(10_000))
                {
                    process.Kill(true);
                    return (-1, string.Empty);
                }

                return (process.ExitCode, output);
            }

            if (Git(repositoryPath, "rev-parse", "--git-dir").Code != 0)
                return null;
            if (Git(repositoryPath, "rev-parse", "--verify", "--quiet", "refs/heads/" + baseBranch + "^{commit}").Code == 0)
                return null;
            var list = Git(repositoryPath, "branch", "--format=%(refname:short)").Out
                .Split((char)10, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(x => !x.StartsWith('(')).Take(15).ToList();
            return list.Count == 0 ? null : string.Join(", ", list);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Crea un reparto di sviluppo dal template (doc 12 §3): tenant + gli agenti, tutti in <b>prova</b> e il reparto in stato <see cref="TenantStatus.Created"/> (nessun lavoro entra).
    /// Solo il CEO. Tutto o niente: l'organizzazione risultante (ORG-4/5, regole del reparto cliente) deve essere valida prima che qualcosa venga scritto.
    /// </summary>
    public async Task<LifecycleResult> CreateDepartmentAsync(DepartmentParameters p, LifecycleActor actor, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(actor);
        if (!actor.IsCeo)
            return await DeniedAsync("department", actor, p.TenantId, ct).ConfigureAwait(false);

        var errors = ValidateDepartment(p).ToList();
        if (errors.Count > 0)
            return LifecycleResult.Invalid(errors);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_tenants.Find(p.TenantId) is not null || Compose().Any(m => m.Tenant == p.TenantId))
                return LifecycleResult.Refused($"Il reparto '{p.TenantId}' esiste già.");

            var roles = DepartmentTemplate.RolesFor(p.TenantId, p.Developers);
            var definition = new TenantDefinition
            {
                Id = p.TenantId, Nome = p.Name.Trim(), Kind = p.Kind, Isolation = p.Isolation, Status = TenantStatus.Created, Stack = p.Stack.Trim(),
                Repositories = [p.Repository], BranchRules = p.BranchRules, CoverageMinimum = p.CoverageMinimum, Developers = p.Developers,
                Roles = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["pm"] = roles.ProjectManager, ["techlead"] = roles.TechLead, ["knowledge"] = roles.KnowledgeKeeper,
                    ["testdesigner"] = roles.TestDesigner, ["testrunner"] = roles.TestRunner, ["security"] = roles.Security,
                },
            };
            for (var i = 0; i < roles.Developers.Count; i++)
                definition.Roles[$"dev{i + 1}"] = roles.Developers[i];

            var texts = DepartmentTemplate.Render(p);
            var manifests = new List<AgentManifest>();
            foreach (var yaml in texts)
            {
                var parsed = AgentManifestParser.Parse(yaml);
                if (!parsed.IsValid)
                    errors.AddRange(parsed.Errors);
                else
                    manifests.Add(parsed.Manifest!);
            }
            if (errors.Count > 0)
                return LifecycleResult.Invalid(errors);

            var validation = OrgValidator.Validate([.. Compose(), .. manifests], _catalog);
            errors.AddRange(validation.Errors);
            errors.AddRange(TenantRules.Check(manifests, [definition]));
            if (errors.Count > 0)
                return LifecycleResult.Invalid(errors);

            for (var i = 0; i < manifests.Count; i++)
            {
                var file = Path.Combine(AgentsDirectory, p.TenantId, manifests[i].Id + ".agent.yaml");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await File.WriteAllTextAsync(file, texts[i], new UTF8Encoding(false), ct).ConfigureAwait(false);
                _hired[(p.TenantId, manifests[i].Id)] = manifests[i];
            }
            _tenants.Save(definition);
            _registry.Replace(Compose());
            await AuditAsync("org.department_created", p.TenantId, p.TenantId, actor, new { tipo = p.Kind.ToString(), isolamento = p.Isolation.ToString(), agenti = manifests.Count, budget = p.DailyBudget }, ct).ConfigureAwait(false);
            return LifecycleResult.Success($"Reparto {p.Name.Trim()} ({p.TenantId}) creato con {manifests.Count} agenti in prova. Per avviare l'onboarding: /reparto avvia {p.TenantId}.");
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Porta il reparto avanti nel percorso: <see cref="TenantStatus.Created"/> → <see cref="TenantStatus.Onboarding"/> (il CEO mette in servizio gli agenti del reparto) →
    /// <see cref="TenantStatus.Operational"/> (il ✅ del CEO dopo il report di onboarding: da qui il reparto accetta lavoro). Solo il CEO.
    /// </summary>
    public async Task<LifecycleResult> SetTenantStatusAsync(string tenantId, TenantStatus to, LifecycleActor actor, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!actor.IsCeo)
            return await DeniedAsync("tenant-status", actor, tenantId, ct).ConfigureAwait(false);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var tenant = _tenants.Find(tenantId);
            if (tenant is null)
                return LifecycleResult.Refused($"Reparto '{tenantId}' sconosciuto.");
            if (to != tenant.Status + 1)
                return LifecycleResult.Refused($"Il reparto è «{tenant.Status}»: il passo successivo è «{tenant.Status + 1}».");

            var activated = 0;
            if (to == TenantStatus.Onboarding)
            {
                var previous = new Dictionary<string, string?>(StringComparer.Ordinal);
                foreach (var m in Compose().Where(m => m.Tenant == tenantId && m.State is AgentState.Probation or AgentState.Draft))
                {
                    previous[$"{tenantId}/{m.Id}"] = _states.GetValueOrDefault($"{tenantId}/{m.Id}");
                    _states[$"{tenantId}/{m.Id}"] = StateNames[AgentState.Active];
                }
                var validation = OrgValidator.Validate(Compose(), _catalog);
                if (!validation.IsValid)
                {
                    foreach (var (key, old) in previous)
                    {
                        if (old is null)
                            _states.Remove(key);
                        else
                            _states[key] = old;
                    }
                    return LifecycleResult.Invalid(validation.Errors);
                }
                activated = previous.Count;
                Directory.CreateDirectory(_overlay);
                await File.WriteAllTextAsync(StatesFile, JsonSerializer.Serialize(_states.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value), new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false), ct).ConfigureAwait(false);
                _registry.Replace(Compose());
            }

            _tenants.Save(new TenantDefinition
            {
                Id = tenant.Id, Nome = tenant.Nome, Kind = tenant.Kind, Isolation = tenant.Isolation, Status = to, Stack = tenant.Stack, Repositories = tenant.Repositories,
                BranchRules = tenant.BranchRules, CoverageMinimum = tenant.CoverageMinimum, Developers = tenant.Developers, Roles = tenant.Roles,
            });
            await AuditAsync("tenant.status_changed", tenantId, tenantId, actor, new { da = tenant.Status.ToString(), a = to.ToString(), agenti_in_servizio = activated }, ct).ConfigureAwait(false);
            return LifecycleResult.Success(to == TenantStatus.Onboarding
                ? $"Onboarding di {tenant.Nome} avviato: {activated} agenti in servizio. Nessun lavoro entra finché non scrivi /reparto operativo {tenantId}."
                : $"{tenant.Nome} è operativo: il reparto accetta lavoro.");
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Applica una patch di self-improvement approvata (doc 11). Solo con un ✅ del CEO (ORG-7): il ciclo propone e misura, il codice applica. La patch deve restare valida per l'intera
    /// organizzazione (ORG-4/5 incluse: promuovere una capability a un figlio richiede che il padre l'abbia già fra i consentiti).
    /// </summary>
    public async Task<LifecycleResult> ApplyPatchAsync(ImprovementPatch patch, LifecycleActor actor, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(actor);
        if (!actor.IsCeo)
            return await DeniedAsync("patch", actor, $"{patch.Tenant}/{patch.AgentId}", ct).ConfigureAwait(false);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_patches.Any(p => p.Patch.ProposalId == patch.ProposalId))
                return LifecycleResult.Refused($"La proposta {patch.ProposalId} è già stata applicata.");
            var current = Compose().FirstOrDefault(m => m.Tenant == patch.Tenant && m.Id == patch.AgentId);
            if (current is null || current.State == AgentState.Retired)
                return LifecycleResult.Refused($"Agente '{patch.AgentId}' sconosciuto o licenziato.");

            var (patched, errors) = ManifestPatcher.Apply(current, patch, _catalog);
            if (patched is null)
                return LifecycleResult.Invalid(errors);
            var applied = new AppliedPatch(patch, current.Versione, patched.Versione, _time.GetUtcNow());
            var trial = _patches.Append(applied).ToList();
            List<AgentManifest> all;
            try
            {
                all = Compose(trial);
            }
            catch (OrganizationException ex)
            {
                return LifecycleResult.Invalid(ex.Errors);
            }
            var validation = OrgValidator.Validate(all, _catalog);
            var tenantErrors = TenantRuleErrors(all, _tenants.All());
            if (!validation.IsValid || tenantErrors.Count > 0)
                return LifecycleResult.Invalid([.. validation.Errors, .. tenantErrors]);

            _patches.Add(applied);
            await SavePatchesAsync(ct).ConfigureAwait(false);
            _registry.Replace(all);
            await AuditAsync("improvement.applied", patch.Tenant, patch.AgentId, actor, new { proposta = patch.ProposalId, versione_prima = applied.VersionBefore, versione_dopo = applied.VersionAfter, privilegi = patch.IncreasesPrivileges, operazioni = patch.Ops.Select(o => o.Kind.ToString()), approvazione = actor.ApprovalId }, ct).ConfigureAwait(false);
            return LifecycleResult.Success($"{patch.AgentId}: versione {applied.VersionBefore} → {applied.VersionAfter}.");
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Annulla una patch (ritorna alla versione precedente). Lo può fare il CEO, o il monitor automatico (<c>improvement.monitor</c>) se togliere la patch non dà all'agente più potere di prima:
    /// l'annullamento automatico di una retrocessione non esiste.
    /// </summary>
    public async Task<LifecycleResult> RollbackPatchAsync(string proposalId, string reason, LifecycleActor actor, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var index = _patches.FindIndex(p => p.Patch.ProposalId == proposalId && p.Active);
            if (index < 0)
                return LifecycleResult.Refused($"Nessuna patch attiva per la proposta {proposalId}.");
            var target = _patches[index];
            var automatic = actor is { Kind: LifecycleActorKind.System, Id: "improvement.monitor" } && !target.Patch.Ops.Any(o => o.Kind == PatchKind.DemoteCapability);
            if (!actor.IsCeo && !automatic)
                return await DeniedAsync("rollback", actor, proposalId, ct).ConfigureAwait(false);

            var trial = _patches.ToList();
            trial[index] = target with { Active = false, RolledBackAt = _time.GetUtcNow(), RollbackReason = reason };
            List<AgentManifest> all;
            try
            {
                all = Compose(trial);
            }
            catch (OrganizationException ex)
            {
                return LifecycleResult.Invalid(ex.Errors);
            }
            var validation = OrgValidator.Validate(all, _catalog);
            if (!validation.IsValid)
                return LifecycleResult.Invalid(validation.Errors);

            _patches[index] = trial[index];
            await SavePatchesAsync(ct).ConfigureAwait(false);
            _registry.Replace(all);
            await _audit.AppendAsync(new WorkforceAuditEvent(target.Patch.Tenant, actor.IsCeo ? "ceo" : "system:improvement", "improvement.rolledback", "agent", target.Patch.AgentId, null, null,
                JsonSerializer.SerializeToElement(new { proposta = proposalId, motivo = reason, automatico = !actor.IsCeo }), null, null, "rolledback"), ct).ConfigureAwait(false);
            return LifecycleResult.Success($"{target.Patch.AgentId}: patch {proposalId} annullata, torna alla versione {target.VersionBefore}.");
        }
        finally { _gate.Release(); }
    }

    private async Task SavePatchesAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(_overlay);
        await File.WriteAllTextAsync(PatchesFile, JsonSerializer.Serialize(_patches, PatchJson), new UTF8Encoding(false), ct).ConfigureAwait(false);
    }

    private static bool IsAllowed(AgentState from, AgentState to) => (from, to) switch
    {
        (AgentState.Retired, _) => false,
        (_, AgentState.Retired) => true,
        (AgentState.Draft, AgentState.Probation) => true,
        (AgentState.Probation, AgentState.Active) => true,
        (AgentState.Active, AgentState.Suspended) => true,
        (AgentState.Suspended, AgentState.Active) => true,
        (AgentState.Active, AgentState.Probation) => true,
        (AgentState.Suspended, AgentState.Probation) => true,
        _ => false,
    };

    /// <summary>Verifica una proposta contro tutta l'organizzazione di oggi. Restituisce il manifest se è accettabile.</summary>
    private (AgentManifest? Manifest, IReadOnlyList<string> Errors) Check(string manifestYaml)
    {
        if (string.IsNullOrWhiteSpace(manifestYaml) || manifestYaml.Length > 32 * 1024)
            return (null, ["Il manifest è vuoto o troppo lungo (massimo 32 KB)."]);
        var parsed = AgentManifestParser.Parse(manifestYaml);
        if (!parsed.IsValid)
            return (null, parsed.Errors);

        var m = parsed.Manifest!;
        var errors = new List<string>();
        var current = Compose();
        if (!current.Any(x => x.Tenant == m.Tenant) && _tenants.Find(m.Tenant) is null)
            errors.Add($"Il tenant '{m.Tenant}' non esiste: un agente non può crearne uno (lo fa il CEO).");
        if (current.Any(x => x.Tenant == m.Tenant && x.Id == m.Id))
            errors.Add($"Esiste già un agente '{m.Id}': un'assunzione non ne sostituisce uno.");
        if (m.Stato is not ("bozza" or "prova"))
            errors.Add("Un nuovo agente nasce in «prova»: solo il CEO attiva (ORG-7). Indicare stato: prova.");
        if (m.RiportaA is null && m.Livello != "direttore")
            errors.Add("Serve un responsabile (riporta_a): solo il direttore non ne ha.");
        if (errors.Count > 0)
            return (null, errors);

        var validation = OrgValidator.Validate([.. current, m], _catalog);
        if (!validation.IsValid)
            return (null, validation.Errors);
        var tenantErrors = TenantRuleErrors([m], _tenants.All());
        return tenantErrors.Count == 0 ? (m, []) : (null, tenantErrors);
    }

    /// <summary>
    /// Le regole che dipendono dal reparto: in un tenant <b>cliente</b> nessun agente ha la shell finché i suoi processi non girano con un utente del sistema operativo dedicato (ADR-013 §6).
    /// Fail closed: l'isolamento va dichiarato dal CEO e predisposto fuori dal codice.
    /// </summary>
    private static List<string> TenantRuleErrors(IEnumerable<AgentManifest> manifests, IReadOnlyList<TenantDefinition> tenants) => TenantRules.Check(manifests, tenants);

    /// <summary>L'organizzazione di oggi: base in git + assunti + stati scelti dal CEO.</summary>
    private List<AgentManifest> Compose() => Compose(_patches);

    private List<AgentManifest> Compose(IReadOnlyList<AppliedPatch> patches)
    {
        var list = new List<AgentManifest>();
        foreach (var m in _baseManifests.Concat(_hired.Values))
            list.Add(_states.TryGetValue($"{m.Tenant}/{m.Id}", out var state) ? WithState(m, state) : m);

        // Le patch attive si applicano in ordine, sopra stati e assunzioni: il repository resta la base e ogni modifica si può togliere.
        foreach (var applied in patches.Where(p => p.Active).OrderBy(p => p.At))
        {
            var index = list.FindIndex(m => m.Tenant == applied.Patch.Tenant && m.Id == applied.Patch.AgentId);
            if (index < 0)
                throw new OrganizationException([$"La patch {applied.Patch.ProposalId} riguarda '{applied.Patch.AgentId}', che non esiste più."]);
            var (patched, errors) = ManifestPatcher.Apply(list[index], applied.Patch, _catalog);
            if (patched is null)
                throw new OrganizationException([$"La patch {applied.Patch.ProposalId} non si applica più: {string.Join("; ", errors)}"]);
            list[index] = patched;
        }
        return list;
    }

    private static AgentManifest WithState(AgentManifest m, string state)
    {
        if (m.Stato == state)
            return m;
        var node = JsonSerializer.SerializeToNode(m)!.AsObject();
        node["stato"] = state;
        return node.Deserialize<AgentManifest>()!;
    }

    private async Task<LifecycleResult> DeniedAsync(string what, LifecycleActor actor, string? subject, CancellationToken ct)
    {
        // Un agente non cambia l'organizzazione: il tentativo è un evento di sicurezza, non un errore qualunque.
        var tenant = actor.Id is { } id ? _registry.Manifests.FirstOrDefault(m => m.Id == id)?.Tenant ?? "personale" : "personale";
        await _audit.AppendAsync(new WorkforceAuditEvent(tenant, actor.Id is null ? "system:org" : "agent:" + actor.Id, "org.denied", "org", subject ?? what, null, null,
            JsonSerializer.SerializeToElement(new { operazione = what, autore = actor.Kind.ToString() }), null, null, "denied"), ct).ConfigureAwait(false);
        return LifecycleResult.Refused("Solo il CEO cambia l'organizzazione (ORG-7): nessun agente assume, attiva, sospende o licenzia.");
    }

    private async Task AuditAsync(string type, string tenant, string agentId, LifecycleActor actor, object data, CancellationToken ct) =>
        await _audit.AppendAsync(new WorkforceAuditEvent(tenant, actor.Kind == LifecycleActorKind.Ceo ? "ceo" : "system:org", type, "agent", agentId, null, null, JsonSerializer.SerializeToElement(data), null, null, "ok"), ct).ConfigureAwait(false);

    /// <summary>Riscrive la riga <c>stato:</c> di un manifest YAML.</summary>
    private sealed class AgentManifestStateEditor(Regex stateLine)
    {
        public string WithState(string yaml, string state) =>
            stateLine.IsMatch(yaml) ? stateLine.Replace(yaml, $"stato: {state}", 1) : yaml.TrimEnd() + $"{Environment.NewLine}stato: {state}{Environment.NewLine}";
    }
}
