using System.Runtime.CompilerServices;
using GECO.Omni.Providers.Anthropic.Cli;
using GECO.Omni.Workforce.Runtime.ClaudeCode;
using Xunit;

namespace GECO.Omni.Workforce.Runtime.ClaudeCode.Tests;

public sealed class RuntimeAndLaunchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wf-runtime-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _work;
    private readonly string _managed;

    public RuntimeAndLaunchTests()
    {
        _work = Directory.CreateDirectory(Path.Combine(_root, "agents", "personale", "ops.calendario", "workspace")).FullName;
        _managed = Directory.CreateDirectory(Path.Combine(_root, "managed", "personale", "ops.calendario")).FullName;
        File.WriteAllText(Path.Combine(_managed, "settings.json"), "{}");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { /* best effort */ }
    }

    private AgentRunRequest Request(Guid? session = null, bool resume = false, string? managed = null) => new()
    {
        Identity = new AgentIdentity("ops.calendario", "personale"),
        SessionId = session ?? Guid.NewGuid(),
        ResumeSession = resume,
        Prompt = "ciao",
        WorkingDirectory = _work,
        ManagedConfigDirectory = managed ?? _managed,
        BuiltInTools = ["Read"],
        Model = "haiku",
        Timeout = TimeSpan.FromSeconds(90),
    };

    private static List<string> Args(ClaudeCliSettings s) => [.. ClaudeCliArgBuilder.BuildStreaming(s, resumeId: null, includePartialMessages: false)];

    private static string After(List<string> args, string flag) => args[args.IndexOf(flag) + 1];

    // ───────────── avvio isolato ─────────────

    [Fact]
    public void L_avvio_esclude_i_settings_dell_utente_e_del_progetto_e_usa_quelli_gestiti()
    {
        var args = Args(ClaudeCodeLaunch.Settings(Request(), new ClaudeCodeRuntimeOptions()));

        Assert.Equal(string.Empty, After(args, "--setting-sources"));
        Assert.Equal(Path.Combine(_managed, "settings.json"), After(args, "--settings"));
        Assert.Contains("--strict-mcp-config", args);
        Assert.Contains("--disable-slash-commands", args);
        Assert.Equal("dontAsk", After(args, "--permission-mode"));
        Assert.Equal("Read", After(args, "--tools"));
        Assert.Equal("haiku", After(args, "--model"));
    }

    [Fact]
    public void L_avvio_non_salta_mai_i_permessi_e_non_usa_bare()
    {
        var args = Args(ClaudeCodeLaunch.Settings(Request(), new ClaudeCodeRuntimeOptions()));
        Assert.DoesNotContain("--dangerously-skip-permissions", args);
        Assert.DoesNotContain("--allow-dangerously-skip-permissions", args);
        Assert.DoesNotContain("--bare", args);
        Assert.DoesNotContain("--no-session-persistence", args);
    }

    [Fact]
    public void Nessun_tool_built_in_vuol_dire_tools_vuoto_non_il_default()
    {
        var args = Args(ClaudeCodeLaunch.Settings(Request() with { BuiltInTools = [] }, new ClaudeCodeRuntimeOptions()));
        Assert.Equal(string.Empty, After(args, "--tools"));
    }

    [Fact]
    public void Una_sessione_nuova_usa_session_id_una_ripresa_usa_resume()
    {
        var id = Guid.NewGuid();
        var nuova = Args(ClaudeCodeLaunch.Settings(Request(id), new ClaudeCodeRuntimeOptions()));
        Assert.Equal(id.ToString("D"), After(nuova, "--session-id"));
        Assert.DoesNotContain("--resume", nuova);

        var ripresa = Args(ClaudeCodeLaunch.Settings(Request(id, resume: true), new ClaudeCodeRuntimeOptions()));
        Assert.Equal(id.ToString("D"), After(ripresa, "--resume"));
        Assert.DoesNotContain("--session-id", ripresa);
    }

    [Fact]
    public void Il_file_mcp_gestito_si_usa_solo_se_esiste()
    {
        Assert.Null(ClaudeCodeLaunch.Settings(Request(), new ClaudeCodeRuntimeOptions()).McpConfigPath);
        File.WriteAllText(Path.Combine(_managed, "mcp.json"), "{}");
        Assert.Equal(Path.Combine(_managed, "mcp.json"), ClaudeCodeLaunch.Settings(Request(), new ClaudeCodeRuntimeOptions()).McpConfigPath);
    }

    [Fact]
    public void Una_configurazione_gestita_dentro_la_cartella_dell_agente_e_rifiutata()
    {
        var inside = Directory.CreateDirectory(Path.Combine(_work, ".claude")).FullName;
        File.WriteAllText(Path.Combine(inside, "settings.json"), "{}");
        Assert.Throws<ArgumentException>(() => ClaudeCodeLaunch.Settings(Request(managed: inside), new ClaudeCodeRuntimeOptions()));
        Assert.Throws<ArgumentException>(() => ClaudeCodeLaunch.Settings(Request(managed: _work), new ClaudeCodeRuntimeOptions()));
    }

    [Fact]
    public void Una_cartella_di_lavoro_dentro_la_configurazione_gestita_e_rifiutata()
    {
        var work = Directory.CreateDirectory(Path.Combine(_managed, "workspace")).FullName;
        var request = Request() with { WorkingDirectory = work };
        Assert.Throws<ArgumentException>(() => ClaudeCodeLaunch.Settings(request, new ClaudeCodeRuntimeOptions()));
    }

    [Fact]
    public void Cartelle_con_un_nome_che_inizia_uguale_non_sono_una_dentro_l_altra()
    {
        // ".../ops.calendario" e ".../ops.calendario-managed" sono disgiunte: il confronto è per segmenti, non per prefisso di testo.
        var managed = Directory.CreateDirectory(_work + "-managed").FullName;
        File.WriteAllText(Path.Combine(managed, "settings.json"), "{}");
        var settings = ClaudeCodeLaunch.Settings(Request(managed: managed), new ClaudeCodeRuntimeOptions());
        Assert.NotNull(settings);
    }

    [Fact]
    public void Senza_settings_gestiti_l_agente_non_parte()
    {
        File.Delete(Path.Combine(_managed, "settings.json"));
        Assert.Throws<FileNotFoundException>(() => ClaudeCodeLaunch.Settings(Request(), new ClaudeCodeRuntimeOptions()));
    }

    [Fact]
    public void Chi_usa_i_connettori_dell_account_carica_solo_le_impostazioni_dell_utente_e_non_ha_strict_mcp()
    {
        var plain = ClaudeCodeLaunch.Settings(Request(), new ClaudeCodeRuntimeOptions());
        var withConnectors = ClaudeCodeLaunch.Settings(Request() with { UseAccountConnectors = true }, new ClaudeCodeRuntimeOptions());

        var a = plain.ExtraArguments!.ToList();
        var b = withConnectors.ExtraArguments!.ToList();
        Assert.Equal(string.Empty, a[a.IndexOf("--setting-sources") + 1]); // nessuna fonte
        Assert.Equal("user", b[b.IndexOf("--setting-sources") + 1]);       // mai project né local: sono quelle che l'agente può scrivere
        Assert.True(plain.StrictMcpConfig);
        Assert.False(withConnectors.StrictMcpConfig);
        Assert.DoesNotContain("project", b);
        Assert.DoesNotContain("local", b);
        Assert.Equal("dontAsk", b[b.IndexOf("--permission-mode") + 1]);
        Assert.False(withConnectors.BypassPermissions);
    }

    [Fact]
    public void Una_sessione_vuota_e_rifiutata()
    {
        Assert.Throws<ArgumentException>(() => ClaudeCodeLaunch.Settings(Request(Guid.Empty), new ClaudeCodeRuntimeOptions()));
    }

    // ───────────── runtime ─────────────

    private sealed class FakeClient(params ClaudeStreamEvent[] events) : IClaudeCliClient
    {
        public string? Cwd { get; private set; }
        public string? Prompt { get; private set; }

        public Task<ClaudeResponse> AskAsync(string prompt, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ClaudeResponse> AskInAsync(string cwd, string prompt, CancellationToken ct = default) => throw new NotSupportedException();
        public void ResetSession(string? cwd = null) { }

        public async IAsyncEnumerable<ClaudeStreamEvent> StreamAsync(string? cwd, string prompt, ClaudeCliCallOptions? options = null, [EnumeratorCancellation] CancellationToken ct = default)
        {
            Cwd = cwd;
            Prompt = prompt;
            foreach (var e in events)
            {
                await Task.Yield();
                yield return e;
            }
        }
    }

    private static async Task<List<AgentRunEvent>> Collect(IAgentRuntime runtime, AgentRunRequest request)
    {
        var list = new List<AgentRunEvent>();
        await foreach (var e in runtime.RunAsync(request))
            list.Add(e);
        return list;
    }

    [Fact]
    public async Task Un_turno_traduce_gli_eventi_e_finisce_con_il_risultato()
    {
        var fake = new FakeClient(
            StreamTranslatorTests.Event(StreamTranslatorTests.Init),
            StreamTranslatorTests.Event(StreamTranslatorTests.Assistant),
            StreamTranslatorTests.Event(StreamTranslatorTests.RateLimit),
            StreamTranslatorTests.Event(StreamTranslatorTests.Result, new ClaudeResponse { Text = "pong" }));
        ClaudeCliSettings? used = null;
        var runtime = new ClaudeCodeAgentRuntime(s => { used = s; return fake; }, new ClaudeCodeRuntimeOptions { ClaudePath = "C:/x/claude.exe" });

        var events = await Collect(runtime, Request());

        Assert.IsType<AgentSessionStarted>(events[0]);
        Assert.IsType<AgentRunCompleted>(events[^1]);
        Assert.Single(events.OfType<AgentRunCompleted>());
        Assert.Equal(_work, fake.Cwd);
        Assert.Equal("ciao", fake.Prompt);
        Assert.Equal("C:/x/claude.exe", used!.ClaudePath);
        Assert.False(used.BypassPermissions);
    }

    [Fact]
    public async Task Uno_stream_senza_risultato_finisce_comunque_con_un_errore()
    {
        var runtime = new ClaudeCodeAgentRuntime(_ => new FakeClient(StreamTranslatorTests.Event(StreamTranslatorTests.Init)), new ClaudeCodeRuntimeOptions());
        var last = Assert.IsType<AgentRunCompleted>((await Collect(runtime, Request()))[^1]);
        Assert.True(last.Result.IsError);
    }

    [Fact]
    public async Task Una_configurazione_sbagliata_non_avvia_il_processo_e_da_un_esito_di_errore()
    {
        var started = false;
        var runtime = new ClaudeCodeAgentRuntime(_ => { started = true; return new FakeClient(); }, new ClaudeCodeRuntimeOptions());
        File.Delete(Path.Combine(_managed, "settings.json"));

        var events = await Collect(runtime, Request());

        Assert.False(started);
        Assert.True(Assert.IsType<AgentRunCompleted>(Assert.Single(events)).Result.IsError);
    }
}
