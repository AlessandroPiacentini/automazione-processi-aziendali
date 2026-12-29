using System.Text;
using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Registry;
using GECO.Omni.Workforce.Runtime.ClaudeCode;

namespace GECO.Omni.Workforce.Provisioning;

/// <summary>Dove stanno gli eseguibili e gli endpoint del nodo, per generare la configurazione degli agenti.</summary>
public sealed class ProvisionerOptions
{
    /// <summary>Radice dei dati del nodo (<c>~/.geco-workforce</c>): <c>agents/&lt;tenant&gt;/&lt;id&gt;</c> e <c>managed/&lt;tenant&gt;/&lt;id&gt;</c>.</summary>
    public required string NodeRoot { get; init; }

    /// <summary>Cartella dei template (<c>workforce/templates</c>).</summary>
    public required string TemplatesDirectory { get; init; }

    /// <summary>Eseguibile (o dll) di <c>GECO.Omni.Workforce.HookRelay</c>.</summary>
    public required string HookRelayPath { get; init; }

    /// <summary>Endpoint loopback dell'hook <c>PreToolUse</c>.</summary>
    public required Uri HookEndpoint { get; init; }

    /// <summary>Eseguibile (o dll) di <c>GECO.Omni.Workforce.Mcp.Bus</c>.</summary>
    public required string McpBusPath { get; init; }

    /// <summary>Endpoint loopback dell'API del bus (ADR-010).</summary>
    public required Uri BusEndpoint { get; init; }

    /// <summary>Gli altri server MCP che un manifest può nominare (<c>geco-calendar</c>…): nome → comando. Un server non elencato qui non parte.</summary>
    public IReadOnlyDictionary<string, McpServerSpec> McpServers { get; init; } = new Dictionary<string, McpServerSpec>();
}

/// <summary>Un agente pronto a lavorare.</summary>
/// <param name="Identity">Agente e tenant.</param>
/// <param name="WorkingDirectory">Cartella dell'agente (l'agente ci scrive).</param>
/// <param name="ManagedConfigDirectory">Configurazione gestita, fuori dalla cartella dell'agente.</param>
/// <param name="BuiltInTools">Tool built-in da caricare (<c>--tools</c>): solo quelli del manifest.</param>
/// <param name="StaticallyAllowedTools">Le voci scritte in <c>permissions.allow</c>.</param>
/// <param name="Model">Alias del modello.</param>
/// <param name="Timeout">Durata massima del turno.</param>
/// <param name="OtherMcpServers">I server MCP del manifest diversi da <c>geco-bus</c>.</param>
/// <param name="UsesAccountConnectors">Vero se l'agente usa connettori dell'account claude.ai (ADR-011).</param>
public sealed record ProvisionedAgent(
    AgentIdentity Identity,
    string WorkingDirectory,
    string ManagedConfigDirectory,
    IReadOnlyList<string> BuiltInTools,
    IReadOnlyList<string> StaticallyAllowedTools,
    string Model,
    TimeSpan Timeout,
    IReadOnlyList<string> OtherMcpServers,
    bool UsesAccountConnectors = false);

/// <summary>
/// Il Provisioner (FR-031, doc 05 §2): dal manifest, in modo <b>idempotente</b> (si rigenera, nessuna modifica manuale), produce
/// <list type="bullet">
/// <item><c>agents/&lt;tenant&gt;/&lt;id&gt;/CLAUDE.md</c>: blocco di sicurezza + template di ruolo + mansione + istruzioni extra (la parte stabile in testa, per la cache del prompt);</item>
/// <item><c>managed/&lt;tenant&gt;/&lt;id&gt;/settings.json</c>: hook <c>PreToolUse</c> fail-closed e permessi statici — <b>fuori</b> dalla cartella dell'agente (ADR-009);</item>
/// <item>per ogni turno, <c>mcp.json</c> con <c>geco-bus</c> e il suo token di turno (ADR-010).</item>
/// </list>
/// I permessi statici sono derivati dal catalogo: entrano in <c>allow</c> solo i tool MCP il cui capability il manifest
/// può mai esercitare (consentita, con approvazione, o di base). Il resto è negato due volte: dai permessi statici e dal PolicyEngine.
/// </summary>
public sealed class AgentProvisioner
{
    private const string BusServer = "geco-bus";

    /// <summary>Il file gestito con le istruzioni dell'agente (letto dal lancio, ClaudeCodeLaunch).</summary>
    public const string InstructionsFile = "instructions.md";

    /// <summary>I connettori dell'account che un manifest può nominare (<c>connettori_claude_ai</c>) e il prefisso dei loro tool nel runtime.</summary>
    private static readonly IReadOnlyDictionary<string, string> Connectors = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["google-calendar"] = "claude_ai_Google_Calendar",
    };

    private readonly ProvisionerOptions _options;
    private readonly CapabilityCatalog _catalog;

    /// <summary>Crea il Provisioner; verifica subito che gli eseguibili e i template esistano.</summary>
    /// <exception cref="FileNotFoundException">Manca un eseguibile o un template.</exception>
    public AgentProvisioner(ProvisionerOptions options, CapabilityCatalog catalog)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        foreach (var (label, path) in new[] { ("HookRelay", options.HookRelayPath), ("Mcp.Bus", options.McpBusPath) })
        {
            if (!File.Exists(path))
                throw new FileNotFoundException($"{label} non trovato: {path}", path);
        }
        foreach (var name in new[] { "blocco-sicurezza.md" })
        {
            if (!File.Exists(Path.Combine(options.TemplatesDirectory, name)))
                throw new FileNotFoundException($"Template mancante: {name}", name);
        }
    }

    /// <summary>Genera (o rigenera) la cartella e la configurazione gestita dell'agente.</summary>
    /// <exception cref="InvalidOperationException">Il manifest nomina un server MCP che il nodo non conosce, o un template che non esiste.</exception>
    public ProvisionedAgent Provision(AgentManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var identity = Identifiers.Identity(manifest.Id, manifest.Tenant);

        var workDir = Path.GetFullPath(Path.Combine(_options.NodeRoot, "agents", manifest.Tenant, manifest.Id));
        var managedDir = Path.GetFullPath(Path.Combine(_options.NodeRoot, "managed", manifest.Tenant, manifest.Id));
        EnsureInside(_options.NodeRoot, workDir);
        EnsureInside(_options.NodeRoot, managedDir);

        var otherServers = manifest.Tool.Mcp.Where(s => s != BusServer).ToList();
        foreach (var server in otherServers)
        {
            if (!_options.McpServers.ContainsKey(server))
                throw new InvalidOperationException($"Il manifest di {manifest.Id} nomina il server MCP '{server}', che questo nodo non conosce.");
        }
        if (!manifest.Tool.Mcp.Contains(BusServer))
            throw new InvalidOperationException($"Il manifest di {manifest.Id} non carica '{BusServer}': l'agente non potrebbe né riferire né chiedere approvazioni.");

        foreach (var connector in manifest.Tool.ConnettoriClaudeAi)
        {
            if (!Connectors.ContainsKey(connector))
                throw new InvalidOperationException($"Il manifest di {manifest.Id} nomina il connettore '{connector}', che Workforce non conosce (noti: {string.Join(", ", Connectors.Keys)}).");
        }

        Directory.CreateDirectory(Path.Combine(workDir, "workspace"));
        Directory.CreateDirectory(managedDir);

        var claudeMd = BuildClaudeMd(manifest);
        File.WriteAllText(Path.Combine(workDir, "CLAUDE.md"), claudeMd, new UTF8Encoding(false));
        // Con --setting-sources "" Claude Code non carica CLAUDE.md: le istruzioni arrivano da QUI, con --append-system-prompt-file, e stanno fuori dalla cartella in cui l'agente scrive.
        File.WriteAllText(Path.Combine(managedDir, InstructionsFile), claudeMd, new UTF8Encoding(false));

        var builtIn = BuiltInToolsOf(manifest);
        var allow = StaticAllow(manifest, builtIn);
        var hook = ClaudeCodeManagedSettings.HookCommand(_options.HookRelayPath, _options.HookEndpoint);
        File.WriteAllText(Path.Combine(managedDir, "settings.json"), ClaudeCodeManagedSettings.Settings(hook, allow), new UTF8Encoding(false));
        // Il mcp.json di un turno precedente porta un token ormai scaduto: non deve restare.
        var mcp = Path.Combine(managedDir, "mcp.json");
        if (File.Exists(mcp))
            File.Delete(mcp);

        return new ProvisionedAgent(identity, workDir, managedDir, builtIn, allow, manifest.Modello.Default, manifest.TaskTimeout, otherServers, manifest.Tool.ConnettoriClaudeAi.Count > 0);
    }

    /// <summary>
    /// Scrive il <c>mcp.json</c> del turno con <c>geco-bus</c> e il suo <paramref name="busToken"/>. Va chiamato prima di ogni
    /// turno e il file va tolto a fine turno (<see cref="EndTurn"/>): un token scaduto non deve restare su disco.
    /// </summary>
    public void PrepareTurn(ProvisionedAgent agent, string busToken)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentException.ThrowIfNullOrWhiteSpace(busToken);

        var servers = new Dictionary<string, McpServerSpec>
        {
            [BusServer] = BusCommand(busToken),
        };
        foreach (var name in agent.OtherMcpServers)
            servers[name] = _options.McpServers[name];

        File.WriteAllText(Path.Combine(agent.ManagedConfigDirectory, "mcp.json"), ClaudeCodeManagedSettings.McpConfig(servers), new UTF8Encoding(false));
    }

    /// <summary>Toglie il <c>mcp.json</c> del turno (e con lui il token).</summary>
    public void EndTurn(ProvisionedAgent agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        var mcp = Path.Combine(agent.ManagedConfigDirectory, "mcp.json");
        if (File.Exists(mcp))
            File.Delete(mcp);
    }

    private McpServerSpec BusCommand(string token)
    {
        var env = new Dictionary<string, string> { ["GECO_BUS_ENDPOINT"] = _options.BusEndpoint.AbsoluteUri, ["GECO_BUS_TOKEN"] = token };
        var path = _options.McpBusPath.Replace('\\', '/');
        return path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? new McpServerSpec("dotnet", [path], env)
            : new McpServerSpec(path, [], env);
    }

    private string BuildClaudeMd(AgentManifest m)
    {
        var sb = new StringBuilder();
        // Parte stabile in testa (sicurezza + ruolo): è il prefisso che la cache del prompt riusa (doc 10, L12).
        sb.AppendLine(File.ReadAllText(Path.Combine(_options.TemplatesDirectory, "blocco-sicurezza.md")).TrimEnd());
        sb.AppendLine();
        if (File.Exists(Path.Combine(_options.TemplatesDirectory, "persona.md")))
        {
            sb.AppendLine(File.ReadAllText(Path.Combine(_options.TemplatesDirectory, "persona.md")).TrimEnd());
            sb.AppendLine();
        }
        sb.AppendLine(RoleTemplate(m).TrimEnd());
        sb.AppendLine();
        sb.AppendLine($"## Chi sei");
        sb.AppendLine();
        sb.AppendLine($"- Nome: {m.Nome} (`{m.Id}`), tenant `{m.Tenant}`, versione {m.Versione}.");
        if (m.RiportaA is not null)
            sb.AppendLine($"- Riporti a: `{m.RiportaA}`.");
        sb.AppendLine();
        sb.AppendLine("## Mansione");
        sb.AppendLine();
        sb.AppendLine(m.Mansione.Trim());
        if (!string.IsNullOrWhiteSpace(m.IstruzioniExtra))
        {
            sb.AppendLine();
            sb.AppendLine("## Istruzioni specifiche");
            sb.AppendLine();
            sb.AppendLine(m.IstruzioniExtra.Trim());
        }

        sb.AppendLine();
        sb.AppendLine("## Cosa puoi fare");
        sb.AppendLine();
        AppendList(sb, "Consentito", m.Permessi.Consentiti);
        AppendList(sb, "Solo con approvazione del CEO (`request_approval`)", m.Permessi.Approvazione);
        sb.AppendLine("- Tutto il resto è vietato e viene bloccato.");
        return sb.ToString();
    }

    private static void AppendList(StringBuilder sb, string title, IReadOnlyList<string> items)
    {
        if (items.Count == 0)
            return;
        sb.AppendLine($"- {title}: {string.Join(", ", items.Select(i => $"`{i}`"))}.");
    }

    private string RoleTemplate(AgentManifest m)
    {
        var name = m.RuoloTemplate ?? m.Livello switch { "direttore" => "direttore", "manager" or "area_manager" => "manager", _ => "operativo-generico" };
        if (name.Contains('/', StringComparison.Ordinal) || name.Contains('\\', StringComparison.Ordinal) || name.Contains("..", StringComparison.Ordinal))
            throw new InvalidOperationException($"Nome di template non valido: '{name}'.");
        var path = Path.Combine(_options.TemplatesDirectory, name + ".md");
        if (!File.Exists(path))
            throw new InvalidOperationException($"Il template di ruolo '{name}' dell'agente {m.Id} non esiste in {_options.TemplatesDirectory}.");
        return File.ReadAllText(path);
    }

    /// <summary>I tool sui file: il PolicyEngine li confina nella cartella di lavoro (<c>nel_workspace</c>, ADR-013).</summary>
    private static readonly string[] FileTools = ["Read", "Write", "Edit", "MultiEdit", "Glob", "Grep"];

    private static List<string> BuiltInToolsOf(AgentManifest m)
    {
        var tools = new List<string>();
        if (m.Tool.WebSearch)
            tools.Add("WebSearch");
        if (m.Tool.Bash is { ValueKind: JsonValueKind.Object })
            tools.Add("Bash");
        if (m.Tool.FileSystem)
            tools.AddRange(FileTools);
        return tools;
    }

    private List<string> StaticAllow(AgentManifest m, List<string> builtIn)
    {
        var permissions = new PermissionSet(m.Permessi.Consentiti, m.Permessi.Approvazione, m.Permessi.Vietati);
        var allow = new SortedSet<string>(StringComparer.Ordinal);

        var servers = m.Tool.Mcp.Concat(m.Tool.ConnettoriClaudeAi.Select(c => Connectors[c]));
        foreach (var server in servers)
        {
            foreach (var mapping in _catalog.Mappings.Where(x => x.ToolPattern.StartsWith($"mcp__{server}__", StringComparison.Ordinal)))
            {
                var capability = _catalog.Find(mapping.Capability)!;
                if (MayExercise(m, permissions, capability))
                    allow.Add(mapping.ToolPattern);
            }
        }

        if (builtIn.Contains("WebSearch"))
            allow.Add("WebSearch");
        foreach (var tool in FileTools.Where(builtIn.Contains))
            allow.Add(tool);
        if (m.Tool.Bash is { ValueKind: JsonValueKind.Object } bash && bash.TryGetProperty("consentiti", out var patterns) && patterns.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in patterns.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)))
                allow.Add($"Bash({p})");
        }
        return [.. allow];
    }

    private static bool MayExercise(AgentManifest m, PermissionSet permissions, CapabilityDefinition capability)
    {
        if (permissions.Evaluate(capability.Name) != PermissionOutcome.Denied)
            return true;
        return capability.Baseline && !m.Permessi.Vietati.Any(d => d != "*" && (d == capability.Name || (d.EndsWith(".*", StringComparison.Ordinal) && capability.Name.StartsWith(d[..^1], StringComparison.Ordinal))));
    }

    private static void EnsureInside(string root, string path)
    {
        var rel = Path.GetRelativePath(Path.GetFullPath(root), path);
        if (rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel))
            throw new InvalidOperationException($"Il percorso '{path}' esce dalla radice del nodo.");
    }
}
