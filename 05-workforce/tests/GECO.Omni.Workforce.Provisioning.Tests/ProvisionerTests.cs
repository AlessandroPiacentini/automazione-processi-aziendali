using System.Text.Json;
using GECO.Omni.Workforce.Provisioning;
using GECO.Omni.Workforce.Registry;
using GECO.Omni.Workforce.Runtime.ClaudeCode;
using Xunit;

namespace GECO.Omni.Workforce.Provisioning.Tests;

public sealed class ProvisionerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wf-prov-" + Guid.NewGuid().ToString("N"));
    private readonly LoadedOrganization _org;
    private readonly string _repo;

    public ProvisionerTests()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Workforce.slnx")))
            dir = dir.Parent;
        _repo = dir?.FullName ?? throw new InvalidOperationException("Radice del repository non trovata.");
        _org = OrganizationLoader.Load(Path.Combine(_repo, "workforce", "agents"));
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "relay.exe"), "x");
        File.WriteAllText(Path.Combine(_root, "bus.exe"), "x");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { /* best effort */ }
    }

    private ProvisionerOptions Options(Dictionary<string, McpServerSpec>? servers = null, string? templates = null) => new()
    {
        NodeRoot = Path.Combine(_root, "node"),
        TemplatesDirectory = templates ?? Path.Combine(_repo, "workforce", "templates"),
        HookRelayPath = Path.Combine(_root, "relay.exe"),
        HookEndpoint = new Uri("http://127.0.0.1:5199/hooks/pre-tool-use"),
        McpBusPath = Path.Combine(_root, "bus.exe"),
        BusEndpoint = new Uri("http://127.0.0.1:5199/bus/"),
        McpServers = servers ?? new Dictionary<string, McpServerSpec> { ["geco-calendar"] = new("C:/geco/calendar.exe", ["--stdio"]) },
    };

    private AgentProvisioner Provisioner(ProvisionerOptions? options = null) => new(options ?? Options(), _org.Catalog);

    private AgentManifest Manifest(string id) => _org.Registry.FindManifest("personale", id)!;

    [Fact]
    public void L_agente_ha_la_cartella_con_il_claude_md_e_la_configurazione_gestita_fuori_dal_workspace()
    {
        var agent = Provisioner().Provision(Manifest("ops.calendario"));

        Assert.True(File.Exists(Path.Combine(agent.WorkingDirectory, "CLAUDE.md")));
        Assert.True(Directory.Exists(Path.Combine(agent.WorkingDirectory, "workspace")));
        Assert.True(File.Exists(Path.Combine(agent.ManagedConfigDirectory, "settings.json")));
        Assert.False(File.Exists(Path.Combine(agent.WorkingDirectory, "settings.json")));
        Assert.False(Directory.Exists(Path.Combine(agent.WorkingDirectory, ".claude")));

        var work = Path.GetFullPath(agent.WorkingDirectory) + Path.DirectorySeparatorChar;
        var managed = Path.GetFullPath(agent.ManagedConfigDirectory) + Path.DirectorySeparatorChar;
        Assert.False(managed.StartsWith(work, StringComparison.OrdinalIgnoreCase));
        Assert.False(work.StartsWith(managed, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(new AgentIdentity("ops.calendario", "personale"), agent.Identity);
        Assert.Equal("sonnet", agent.Model);
        Assert.Equal(TimeSpan.FromMinutes(10), agent.Timeout);
    }

    [Fact]
    public void Il_claude_md_ha_in_testa_la_parte_stabile_e_poi_mansione_e_regole()
    {
        var agent = Provisioner().Provision(Manifest("ops.calendario"));
        var text = File.ReadAllText(Path.Combine(agent.WorkingDirectory, "CLAUDE.md"));

        Assert.StartsWith("## Sicurezza (non modificabile)", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("## Sicurezza", StringComparison.Ordinal) < text.IndexOf("## Ruolo", StringComparison.Ordinal));
        Assert.True(text.IndexOf("## Ruolo", StringComparison.Ordinal) < text.IndexOf("## Mansione", StringComparison.Ordinal));
        Assert.Contains("Gestisce il calendario di Alessandro", text, StringComparison.Ordinal);
        Assert.Contains("Non fissare appuntamenti prima delle 9:00", text, StringComparison.Ordinal);
        Assert.Contains("`ops.calendario`", text, StringComparison.Ordinal);
        Assert.Contains("`mgr.operations`", text, StringComparison.Ordinal);
        Assert.Contains("`calendar.delete`", text, StringComparison.Ordinal);
        Assert.DoesNotContain("hook", text.Split("## Mansione")[1], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Il_settings_ha_l_hook_fail_closed_e_non_spegne_gli_hook()
    {
        var agent = Provisioner().Provision(Manifest("ops.calendario"));
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(agent.ManagedConfigDirectory, "settings.json")));
        var root = doc.RootElement;

        Assert.False(root.GetProperty("disableAllHooks").GetBoolean());
        Assert.Equal("dontAsk", root.GetProperty("permissions").GetProperty("defaultMode").GetString());
        var hook = root.GetProperty("hooks").GetProperty("PreToolUse")[0];
        Assert.Equal("*", hook.GetProperty("matcher").GetString());
        var entry = hook.GetProperty("hooks")[0];
        Assert.Equal("command", entry.GetProperty("type").GetString());
        var command = entry.GetProperty("command").GetString()!;
        Assert.EndsWith("|| exit 2", command, StringComparison.Ordinal);
        Assert.StartsWith("timeout 9 ", command, StringComparison.Ordinal); // un hook lento non deve lasciar passare la tool call
        Assert.Contains("http://127.0.0.1:5199/hooks/pre-tool-use", command, StringComparison.Ordinal);
    }

    [Fact]
    public void I_permessi_statici_sono_solo_i_tool_che_il_manifest_puo_esercitare()
    {
        var agent = Provisioner().Provision(Manifest("ops.calendario"));
        var allow = agent.StaticallyAllowedTools;

        // consentiti, con approvazione e di base
        Assert.Contains("mcp__claude_ai_Google_Calendar__list_events", allow);
        Assert.Contains("mcp__claude_ai_Google_Calendar__create_event", allow);
        Assert.Contains("mcp__claude_ai_Google_Calendar__update_event", allow);
        Assert.Contains("mcp__claude_ai_Google_Calendar__delete_event", allow);
        Assert.Contains("mcp__claude_ai_Google_Calendar__respond_to_event", allow);
        // il connettore porta con sé Gmail, Drive, Docs…: nessuno di questi tool è fra i permessi statici
        Assert.DoesNotContain(allow, t => t.StartsWith("mcp__claude_ai_Gmail", StringComparison.Ordinal) || t.StartsWith("mcp__claude_ai_Google_Drive", StringComparison.Ordinal));
        Assert.Contains("mcp__geco-bus__notify_user", allow);
        Assert.Contains("mcp__geco-bus__request_approval", allow);
        Assert.Contains("mcp__geco-bus__complete_task", allow);
        // non sono nei suoi permessi: delega e messaggi laterali
        Assert.DoesNotContain("mcp__geco-bus__delegate_task", allow);
        Assert.DoesNotContain("mcp__geco-bus__send_to_agent", allow);
        Assert.All(allow, t => Assert.StartsWith("mcp__", t, StringComparison.Ordinal));

        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(agent.ManagedConfigDirectory, "settings.json")));
        Assert.Equal(allow.Count, doc.RootElement.GetProperty("permissions").GetProperty("allow").GetArrayLength());
    }

    [Fact]
    public void Un_agente_senza_bash_ne_web_non_carica_nessun_tool_built_in()
    {
        Assert.Empty(Provisioner().Provision(Manifest("ops.calendario")).BuiltInTools);
    }

    [Fact]
    public void Bash_e_web_search_entrano_solo_se_il_manifest_li_chiede()
    {
        var m = Manifest("ops.calendario");
        var withTools = new AgentManifest
        {
            ApiVersion = m.ApiVersion, Kind = m.Kind, Id = m.Id, Tenant = m.Tenant, Nome = m.Nome, Livello = m.Livello, RiportaA = m.RiportaA,
            RuoloTemplate = m.RuoloTemplate, Mansione = m.Mansione, Modello = m.Modello, Runtime = m.Runtime, Permessi = m.Permessi, Budget = m.Budget,
            Tool = new ToolSpec
            {
                Mcp = ["geco-bus"],
                WebSearch = true,
                Bash = JsonDocument.Parse("""{"consentiti":["dotnet build*","git status"]}""").RootElement.Clone(),
            },
        };

        var agent = Provisioner().Provision(withTools);

        Assert.Equal(["WebSearch", "Bash"], agent.BuiltInTools);
        Assert.Contains("Bash(dotnet build*)", agent.StaticallyAllowedTools);
        Assert.Contains("Bash(git status)", agent.StaticallyAllowedTools);
        Assert.Contains("WebSearch", agent.StaticallyAllowedTools);
    }

    [Fact]
    public void Un_divieto_esplicito_toglie_anche_la_capability_di_base_dai_permessi_statici()
    {
        var m = Manifest("ops.calendario");
        var muto = new AgentManifest
        {
            ApiVersion = m.ApiVersion, Kind = m.Kind, Id = m.Id, Tenant = m.Tenant, Nome = m.Nome, Livello = m.Livello, RiportaA = m.RiportaA,
            RuoloTemplate = m.RuoloTemplate, Mansione = m.Mansione, Modello = m.Modello, Runtime = m.Runtime, Budget = m.Budget,
            Tool = new ToolSpec { Mcp = ["geco-bus"] },
            Permessi = new PermissionSpec { Consentiti = ["calendar.read"], Vietati = ["*", "bus.notify"] },
        };

        var allow = Provisioner().Provision(muto).StaticallyAllowedTools;

        Assert.DoesNotContain("mcp__geco-bus__notify_user", allow);
        Assert.Contains("mcp__geco-bus__complete_task", allow);
    }

    [Fact]
    public void Il_mcp_json_nasce_per_turno_col_token_nell_env_e_sparisce_a_fine_turno()
    {
        var provisioner = Provisioner();
        var agent = provisioner.Provision(Manifest("ops.calendario"));
        var mcpPath = Path.Combine(agent.ManagedConfigDirectory, "mcp.json");
        Assert.False(File.Exists(mcpPath));

        provisioner.PrepareTurn(agent, "TOKEN-DI-PROVA-1234567890");

        using var doc = JsonDocument.Parse(File.ReadAllText(mcpPath));
        var servers = doc.RootElement.GetProperty("mcpServers");
        var bus = servers.GetProperty("geco-bus");
        Assert.Equal("stdio", bus.GetProperty("type").GetString());
        Assert.EndsWith("bus.exe", bus.GetProperty("command").GetString(), StringComparison.Ordinal);
        Assert.Equal("TOKEN-DI-PROVA-1234567890", bus.GetProperty("env").GetProperty("GECO_BUS_TOKEN").GetString());
        Assert.Equal("http://127.0.0.1:5199/bus/", bus.GetProperty("env").GetProperty("GECO_BUS_ENDPOINT").GetString());
        Assert.False(bus.GetProperty("args").EnumerateArray().Any(a => a.GetString()!.Contains("TOKEN", StringComparison.Ordinal)), "il token non va fra gli argomenti (si vedrebbe nell'elenco dei processi)");
        Assert.False(servers.TryGetProperty("geco-calendar", out _)); // il calendario è il connettore dell'account, non un server nostro

        provisioner.EndTurn(agent);
        Assert.False(File.Exists(mcpPath));
        provisioner.EndTurn(agent); // idempotente
    }

    [Fact]
    public void Un_token_nuovo_sostituisce_il_vecchio_e_il_riprovisioning_toglie_il_mcp_json_scaduto()
    {
        var provisioner = Provisioner();
        var agent = provisioner.Provision(Manifest("ops.calendario"));
        provisioner.PrepareTurn(agent, "primo-token-abbastanza-lungo-0000");
        provisioner.PrepareTurn(agent, "secondo-token-abbastanza-lungo-1111");

        var text = File.ReadAllText(Path.Combine(agent.ManagedConfigDirectory, "mcp.json"));
        Assert.DoesNotContain("primo-token", text, StringComparison.Ordinal);
        Assert.Contains("secondo-token", text, StringComparison.Ordinal);

        provisioner.Provision(Manifest("ops.calendario"));
        Assert.False(File.Exists(Path.Combine(agent.ManagedConfigDirectory, "mcp.json")));
    }

    [Fact]
    public void Il_provisioning_e_idempotente_e_non_tocca_il_workspace()
    {
        var provisioner = Provisioner();
        var first = provisioner.Provision(Manifest("ops.calendario"));
        var marker = Path.Combine(first.WorkingDirectory, "workspace", "lavoro.txt");
        File.WriteAllText(marker, "in corso");
        File.WriteAllText(Path.Combine(first.WorkingDirectory, "CLAUDE.md"), "MODIFICATO A MANO");

        var second = provisioner.Provision(Manifest("ops.calendario"));

        Assert.Equal(first.WorkingDirectory, second.WorkingDirectory);
        Assert.Equal(first.ManagedConfigDirectory, second.ManagedConfigDirectory);
        Assert.Equal(first.StaticallyAllowedTools, second.StaticallyAllowedTools);
        Assert.Equal("in corso", File.ReadAllText(marker));
        Assert.StartsWith("## Sicurezza", File.ReadAllText(Path.Combine(second.WorkingDirectory, "CLAUDE.md")), StringComparison.Ordinal);
    }

    [Fact]
    public void Un_server_mcp_che_il_nodo_non_conosce_non_parte()
    {
        var provisioner = Provisioner(Options(servers: new Dictionary<string, McpServerSpec>()));
        var m = Manifest("ops.calendario");
        var node = System.Text.Json.JsonSerializer.SerializeToNode(m)!.AsObject();
        node["tool"]!["mcp"] = new System.Text.Json.Nodes.JsonArray("geco-bus", "geco-calendar");
        var withLocalServer = node.Deserialize<AgentManifest>()!;

        var ex = Assert.Throws<InvalidOperationException>(() => provisioner.Provision(withLocalServer));
        Assert.Contains("geco-calendar", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Chi_usa_il_connettore_google_lo_dichiara_e_gli_altri_no()
    {
        var provisioner = Provisioner();
        Assert.True(provisioner.Provision(Manifest("ops.calendario")).UsesAccountConnectors);
        Assert.False(provisioner.Provision(Manifest("mgr.operations")).UsesAccountConnectors);
    }

    [Fact]
    public void Un_connettore_sconosciuto_non_parte()
    {
        var node = System.Text.Json.JsonSerializer.SerializeToNode(Manifest("ops.calendario"))!.AsObject();
        node["tool"]!["connettori_claude_ai"] = new System.Text.Json.Nodes.JsonArray("gmail");
        var ex = Assert.Throws<InvalidOperationException>(() => Provisioner().Provision(node.Deserialize<AgentManifest>()!));
        Assert.Contains("gmail", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Senza_geco_bus_l_agente_non_si_provisiona()
    {
        var m = Manifest("ops.calendario");
        var noBus = new AgentManifest
        {
            ApiVersion = m.ApiVersion, Kind = m.Kind, Id = m.Id, Tenant = m.Tenant, Nome = m.Nome, Livello = m.Livello, RiportaA = m.RiportaA,
            RuoloTemplate = m.RuoloTemplate, Mansione = m.Mansione, Permessi = m.Permessi, Budget = m.Budget, Tool = new ToolSpec { Mcp = ["geco-calendar"] },
        };
        Assert.Throws<InvalidOperationException>(() => Provisioner().Provision(noBus));
    }

    [Fact]
    public void Un_template_inesistente_o_con_percorso_e_rifiutato()
    {
        var m = Manifest("ops.calendario");
        AgentManifest With(string template) => new()
        {
            ApiVersion = m.ApiVersion, Kind = m.Kind, Id = m.Id, Tenant = m.Tenant, Nome = m.Nome, Livello = m.Livello, RiportaA = m.RiportaA,
            RuoloTemplate = template, Mansione = m.Mansione, Permessi = m.Permessi, Budget = m.Budget, Tool = m.Tool,
        };
        Assert.Throws<InvalidOperationException>(() => Provisioner().Provision(With("non-esiste")));
        Assert.Throws<InvalidOperationException>(() => Provisioner().Provision(With("../../etc/passwd")));
        Assert.Throws<InvalidOperationException>(() => Provisioner().Provision(With("a\\b")));
    }

    [Fact]
    public void Manca_un_eseguibile_o_il_blocco_di_sicurezza_e_il_provisioner_non_nasce()
    {
        Assert.Throws<FileNotFoundException>(() => Provisioner(Options().WithRelay(Path.Combine(_root, "assente.exe"))));
        var emptyTemplates = Path.Combine(_root, "t");
        Directory.CreateDirectory(emptyTemplates);
        Assert.Throws<FileNotFoundException>(() => Provisioner(Options(templates: emptyTemplates)));
    }

    [Fact]
    public void Un_id_che_prova_a_uscire_dalla_radice_e_rifiutato_prima_di_scrivere()
    {
        var m = Manifest("ops.calendario");
        var evil = new AgentManifest
        {
            ApiVersion = m.ApiVersion, Kind = m.Kind, Id = "ops.calendario", Tenant = "../fuori", Nome = m.Nome, Livello = m.Livello, RiportaA = m.RiportaA,
            RuoloTemplate = m.RuoloTemplate, Mansione = m.Mansione, Permessi = m.Permessi, Budget = m.Budget, Tool = m.Tool,
        };
        Assert.Throws<ArgumentException>(() => Provisioner().Provision(evil));
        Assert.False(Directory.Exists(Path.Combine(_root, "fuori")));
    }

    [Fact]
    public void Manager_e_direttore_usano_il_loro_template()
    {
        var provisioner = Provisioner();
        var dir = provisioner.Provision(Manifest("dir.generale"));
        var mgr = provisioner.Provision(Manifest("mgr.operations"));

        Assert.Contains("Direttore Generale", File.ReadAllText(Path.Combine(dir.WorkingDirectory, "CLAUDE.md")), StringComparison.Ordinal);
        Assert.Contains("sei un manager", File.ReadAllText(Path.Combine(mgr.WorkingDirectory, "CLAUDE.md")), StringComparison.OrdinalIgnoreCase);
    }
}

internal static class OptionsExtensions
{
    public static ProvisionerOptions WithRelay(this ProvisionerOptions o, string relay) => new()
    {
        NodeRoot = o.NodeRoot, TemplatesDirectory = o.TemplatesDirectory, HookRelayPath = relay, HookEndpoint = o.HookEndpoint,
        McpBusPath = o.McpBusPath, BusEndpoint = o.BusEndpoint, McpServers = o.McpServers,
    };
}
