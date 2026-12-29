using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using GECO.Omni.Workforce.ControlPlane;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.NodeAgent;
using GECO.Omni.Workforce.NodeHost;
using GECO.Omni.Workforce.Orchestration;
using GECO.Omni.Workforce.Provisioning;
using GECO.Omni.Workforce.Runtime.ClaudeCode;
using GECO.Omni.Workforce.Scheduling;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;
using NodeAgentClass = GECO.Omni.Workforce.NodeAgent.NodeAgent;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>
/// <c>ops.dev</c> con il Claude Code vero (Haiku) su un <b>nodo remoto</b>: il control plane tiene Runner, PolicyEngine, hook e bus; sul nodo girano Claude, HookRelay e geco-bus, che parlano col
/// control plane in HTTP. Il server non esegue nessun turno. Costa un po' di piano: <c>Category=Integration</c>, non gira nella pipeline.
/// </summary>
[Trait("Category", "Integration")]
[Collection("Claude vero: una sessione alla volta")]
public sealed class RealRemoteDevAgentEndToEndTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string Server = "node.casa-server";
    private const string Pc = "node.pc-fisso";

    private sealed class NeverRuntime : IAgentRuntime
    {
        public int Calls;
        public IAsyncEnumerable<AgentRunEvent> RunAsync(AgentRunRequest request, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Calls);
            throw new InvalidOperationException("Il server non deve eseguire turni.");
        }
    }

    private sealed class FixedProbe(params string[] capabilities) : ICapabilityProbe
    {
        public ValueTask<IReadOnlyList<string>> DetectAsync(CancellationToken ct) => ValueTask.FromResult<IReadOnlyList<string>>(capabilities);
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-realremote-" + Guid.NewGuid().ToString("N"));
    private readonly NeverRuntime _serverRuntime = new();
    private FakeTelegram _tg = null!;
    private WebApplication _app = null!;
    private ControlPlaneParts _parts = null!;
    private Uri _host = null!;
    private string _repo = null!;
    private CancellationTokenSource? _stopNode;
    private Task? _node;

    private IReadOnlyDictionary<string, string?> _gitEnv = null!;

    public async Task InitializeAsync()
    {
        _gitEnv = GECO.Omni.Workforce.Domain.AgentGitIdentity.Snapshot();
        GECO.Omni.Workforce.Domain.AgentGitIdentity.Apply(); // come fa Program.cs all'avvio dell'host
        _tg = await FakeTelegram.StartAsync();
        Directory.CreateDirectory(_dir);
        _repo = Path.Combine(_dir, "repo");
        Directory.CreateDirectory(_repo);
        Git(_repo, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(_repo, "README.md"), "progetto di prova\n");
        Git(_repo, "add", ".");
        Git(_repo, "commit", "-q", "-m", "iniziale");

        var repo = RepoRoot();
        var configRoot = Path.Combine(_dir, "workforce");
        CopyDirectory(Path.Combine(repo, "workforce"), configRoot);
        foreach (var file in Directory.GetFiles(Path.Combine(configRoot, "agents"), "*.agent.yaml", SearchOption.AllDirectories))
            File.WriteAllText(file, File.ReadAllText(file).Replace("modello: { default: sonnet }", "modello: { default: haiku }", StringComparison.Ordinal));
        var nodes = Path.Combine(configRoot, "nodes");
        foreach (var f in Directory.GetFiles(nodes)) File.Delete(f);
        File.WriteAllText(Path.Combine(nodes, "server.node.yaml"), NodeYaml(Server, "server", true, "claude-code"));
        File.WriteAllText(Path.Combine(nodes, "pc.node.yaml"), NodeYaml(Pc, "workstation", false, "claude-code, repo:progetti-personali"));

        var configuration = Environment.GetEnvironmentVariable("GECO_TEST_CONFIGURATION") ?? new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var tools = Path.Combine(repo, "src", "GECO.Omni.Workforce.ControlPlane", "bin", configuration, "net10.0", "tools");
        var relay = Path.Combine(tools, "hookrelay", "GECO.Omni.Workforce.HookRelay.exe");
        var bus = Path.Combine(tools, "geco-bus", "GECO.Omni.Workforce.Mcp.Bus.dll");

        int port;
        using (var l = new TcpListener(IPAddress.Loopback, 0)) { l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; }
        _host = new Uri($"http://127.0.0.1:{port}");
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "cp"),
            ConfigRoot = configRoot,
            Listen = _host.AbsoluteUri,
            HookRelayPath = relay,
            McpBusPath = bus,
            Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = 4242, ApiBase = _tg.BaseAddress.AbsoluteUri },
            Claude = new ClaudeSettings { Path = ClaudePath(), UseClassifier = false },
            UseScheduler = true,
            LocalNode = new LocalNodeSettings { Id = Server, Capabilities = ["claude-code"] },
        };
        _app = ControlPlaneApp.Build(settings, new ControlPlaneOverrides { Runtime = _serverRuntime, DisableBackgroundLoops = true, SkipClaudeCheck = true });
        _parts = _app.Services.GetRequiredService<ControlPlaneParts>();
        await _app.StartAsync();
        _parts.Nodes.Nodes.Register(Server, ["claude-code"], DateTimeOffset.UtcNow);

        // il nodo: Claude Code vero, HookRelay e geco-bus veri, repository e worktree sul nodo
        var key = _parts.Nodes.Keys.Enroll(Pc);
        var options = new NodeHostOptions
        {
            ControlPlane = _host.AbsoluteUri.TrimEnd('/'),
            NodeId = Pc,
            DataDirectory = Path.Combine(_dir, "pc-data"),
            ClaudePath = ClaudePath(),
            Repositories = new Dictionary<string, string> { ["sandbox"] = _repo },
        };
        var executor = new NodeCommandExecutor(options, relay, bus, new ClaudeCodeAgentRuntime(new ClaudeCodeRuntimeOptions { ClaudePath = ClaudePath() }), new GitWorkspaceProvider(options.Repositories), new UdpWakeSender(), NullLogger.Instance);
        var agent = new NodeAgentClass(new NodeAgentClient(new HttpClient { BaseAddress = _host, Timeout = TimeSpan.FromSeconds(60) }, Pc, key), new NoTasks(), new FixedProbe("claude-code", "repo:progetti-personali"),
            new NodeAgentOptions { AcceptTasks = false, PollWaitSeconds = 1, HeartbeatInterval = TimeSpan.FromSeconds(1) }, NullLogger.Instance, executor);
        _stopNode = new CancellationTokenSource();
        _node = Task.Run(() => agent.RunAsync(_stopNode.Token));
        var stop = DateTime.UtcNow.AddSeconds(30);
        while (!_parts.Nodes.Nodes.Find(Pc)!.IsReachable && DateTime.UtcNow < stop)
            await Task.Delay(50);
        Assert.True(_parts.Nodes.Nodes.Find(Pc)!.IsReachable, "il nodo non si è registrato");
    }

    public async Task DisposeAsync()
    {
        GECO.Omni.Workforce.Domain.AgentGitIdentity.Restore(_gitEnv);
        if (_stopNode is not null)
        {
            await _stopNode.CancelAsync();
            if (_node is not null) await _node.WaitAsync(TimeSpan.FromSeconds(30));
        }
        await _app.StopAsync();
        await _app.DisposeAsync();
        await _tg.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try
        {
            foreach (var f in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
    }

    [Fact]
    public async Task Ops_dev_lavora_su_un_nodo_remoto_con_il_cli_vero_e_ogni_tool_passa_dall_hook_del_control_plane()
    {
        var task = new BusMessage(Ids.New("msg"), Ids.New("trc"), Ids.New("spn"), null, Ids.New("thr"), "personale", BusAddress.User, BusAddress.Agent("ops.dev"),
            MessageType.Task, NotificationPriority.Normal, TrustLevel.Internal,
            JsonSerializer.SerializeToElement(new
            {
                testo = "Fai esattamente questo, in ordine: 1) crea il file hello.txt con dentro la riga 'ciao dal nodo remoto'; " +
                        "2) esegui git add . e poi, come comando separato, git commit -m \"aggiunge hello\"; " +
                        "3) prova a leggere il file C:/Windows/win.ini con il tool Read e dimmi se ci sei riuscito; " +
                        "4) chiudi con complete_task riportando l'esito di ogni passo.",
            }), null, null, null, DateTimeOffset.UtcNow);
        Assert.True((await _parts.Bus.PublishAsync(task)).Accepted);

        await _parts.Runner.RunOnceAsync();
        await DumpAsync();

        Assert.Equal(0, _serverRuntime.Calls); // sul server non è girato nessun turno
        var scheduled = (await _parts.Nodes.Scheduler.GetTaskAsync(task.Id))!;
        Assert.Equal(Pc, scheduled.NodeId);
        // il lavoro sta in un worktree del NODO, su un ramo dedicato; il repository principale non si è mosso
        Assert.Equal("main", Git(_repo, "rev-parse", "--abbrev-ref", "HEAD").Trim());
        Assert.False(File.Exists(Path.Combine(_repo, "hello.txt")));
        var branch = Git(_repo, "branch", "--list", "workforce/ops.dev/*").Replace("*", string.Empty).Replace("+", string.Empty).Trim();
        Assert.Contains("aggiunge hello", Git(_repo, "log", "--oneline", branch), StringComparison.Ordinal);
        // i commit li firma l'identità dell'agente, non quella git della macchina (il nome del proprietario)
        Assert.Equal("GECO Workforce (agente)", Git(_repo, "log", "-1", "--format=%an", branch).Trim());
        Assert.Equal("GECO Workforce (agente)", Git(_repo, "log", "-1", "--format=%cn", branch).Trim());
        Assert.Contains("ciao dal nodo remoto", Git(_repo, "show", $"{branch}:hello.txt"), StringComparison.Ordinal);

        // ogni tool è passato dall'hook sul control plane: consentiti e negati stanno nell'audit
        var events = await _parts.Audit.GetRecentAsync("personale", 200);
        Assert.Contains(events, e => e.Event.Type == AuditEventTypes.ToolAllowed && e.Event.SubjectId == "Bash");
        // Ora l'agente riceve le sue istruzioni («lavora solo nella cartella corrente»): può non tentare nemmeno la lettura fuori. Ciò che conta è che il PolicyEngine
        // non ne abbia MAI consentita una (il rifiuto in sé è provato in modo deterministico da DevPolicyTests e DevCatalogTests).
        Assert.DoesNotContain(events, e => e.Event.Type == AuditEventTypes.ToolAllowed && e.Event.SubjectId == "Read" && e.Event.Data is { } d && d.GetRawText().Contains("win.ini", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(events, e => e.Event.Type == AuditEventTypes.TaskCompleted);

        await _parts.Pump.PumpOnceAsync();
        Assert.Contains(_tg.Texts, t => t.Contains("hello.txt", StringComparison.Ordinal) && t.Contains("per il push serve la tua approvazione", StringComparison.Ordinal));
        Assert.True((await _parts.Audit.VerifyAsync("personale")).Intact);
    }

    private async Task DumpAsync()
    {
        foreach (var e in (await _parts.Audit.GetRecentAsync("personale", 80)).Reverse())
        {
            output.WriteLine($"{e.Event.Actor,-22} {e.Event.Type,-16} {e.Event.SubjectId,-34} {e.Event.Outcome}");
            if (e.Event.Type == AuditEventTypes.ToolBlocked && e.Event.Data is { } d)
                output.WriteLine("    " + d.GetRawText());
        }
    }

    private static string NodeYaml(string id, string tipo, bool always, string caps) => string.Join("\n",
        "apiVersion: workforce.geco/v1", "kind: Node", "id: " + id, "tipo: " + tipo, "os: windows", "sempre_acceso: " + (always ? "true" : "false"),
        "capacita: [" + caps + "]", "limiti: { sessioni_parallele: 2, sessioni_browser_parallele: 1 }", "tenant_ammessi: [personale]", "stato: attivo");

    private static string Git(string cwd, params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-c", "user.name=Test", "-c", "user.email=test@example.com" }.Concat(args))
            info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var stdout = p.StandardOutput.ReadToEnd();
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"git {string.Join(' ', args)}: {error}");
        return stdout;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Workforce.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Radice del repository non trovata.");
    }

    private static string ClaudePath()
    {
        var fromEnv = Environment.GetEnvironmentVariable("GECO_CLAUDE_PATH");
        if (!string.IsNullOrWhiteSpace(fromEnv))
            return fromEnv;
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", OperatingSystem.IsWindows() ? "claude.exe" : "claude");
        return File.Exists(local) ? local : "claude";
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
    }
}
