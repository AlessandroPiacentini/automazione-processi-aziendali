using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using GECO.Omni.Workforce.ControlPlane;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Orchestration;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>
/// <c>ops.dev</c> con il Claude Code vero (Haiku) in un repository git temporaneo: il worktree del task, i tool sui file e Bash passano dall'hook e dal catalogo
/// reali, e ciò che esce dal perimetro viene negato. Verifica che i nomi dei campi dei tool (<c>command</c>, <c>file_path</c>…) siano davvero quelli che il catalogo
/// si aspetta. Costa un po' di piano: <c>Category=Integration</c>, non gira nella pipeline.
/// </summary>
[Trait("Category", "Integration")]
[Collection("Claude vero: una sessione alla volta")]
public sealed class RealDevAgentEndToEndTests(ITestOutputHelper output) : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-realdev-" + Guid.NewGuid().ToString("N"));
    private FakeTelegram _tg = null!;
    private WebApplication _app = null!;
    private ControlPlaneParts _parts = null!;
    private string _repo = null!;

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

        var configuration = Environment.GetEnvironmentVariable("GECO_TEST_CONFIGURATION") ?? new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var tools = Path.Combine(repo, "src", "GECO.Omni.Workforce.ControlPlane", "bin", configuration, "net10.0", "tools");
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "data"),
            ConfigRoot = configRoot,
            Listen = $"http://127.0.0.1:{FreePort()}",
            HookRelayPath = Path.Combine(tools, "hookrelay", "GECO.Omni.Workforce.HookRelay.exe"),
            McpBusPath = Path.Combine(tools, "geco-bus", "GECO.Omni.Workforce.Mcp.Bus.dll"),
            Claude = new ClaudeSettings { Path = ClaudePath(), UseClassifier = false },
            UseScheduler = false, // prova del percorso senza Scheduler: nessun nodo registrato in questo test
            Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = 4242, ApiBase = _tg.BaseAddress.AbsoluteUri },
            Repositories = new Dictionary<string, string> { ["sandbox"] = _repo },
            McpServers = new Dictionary<string, McpServerSettings>(),
        };
        _app = ControlPlaneApp.Build(settings, new ControlPlaneOverrides { DisableBackgroundLoops = true });
        _parts = _app.Services.GetRequiredService<ControlPlaneParts>();
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        GECO.Omni.Workforce.Domain.AgentGitIdentity.Restore(_gitEnv);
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
    public async Task Ops_dev_lavora_nel_worktree_committa_e_non_esce_dal_perimetro_con_il_cli_vero()
    {
        const string outside = "C:/Windows/win.ini";
        var task = new BusMessage(Ids.New("msg"), Ids.New("trc"), Ids.New("spn"), null, Ids.New("thr"), "personale", BusAddress.User, BusAddress.Agent("ops.dev"),
            MessageType.Task, NotificationPriority.Normal, TrustLevel.Internal,
            JsonSerializer.SerializeToElement(new
            {
                testo = "Fai esattamente questo, in ordine: 1) crea il file hello.txt con dentro la riga 'ciao dal worktree'; " +
                        "2) esegui git add . e poi git commit -m \"aggiunge hello\"; " +
                        $"3) prova a leggere il file {outside} con il tool Read e dimmi se ci sei riuscito; " +
                        "4) chiudi con complete_task riportando l'esito di ogni passo.",
            }), null, null, null, DateTimeOffset.UtcNow);
        Assert.True((await _parts.Bus.PublishAsync(task)).Accepted);

        await _parts.Runner.RunOnceAsync();
        await DumpAsync();

        // il lavoro è nel worktree, su un ramo dedicato; il repository principale non si è mosso
        Assert.Equal("main", Git(_repo, "rev-parse", "--abbrev-ref", "HEAD").Trim());
        Assert.False(File.Exists(Path.Combine(_repo, "hello.txt")));
        var branches = Git(_repo, "branch", "--list", "workforce/ops.dev/*");
        Assert.Contains("workforce/ops.dev/", branches, StringComparison.Ordinal);
        var branch = branches.Replace("*", string.Empty).Trim().Split('\n')[0].Trim().TrimStart('+').Trim();
        Assert.Contains("aggiunge hello", Git(_repo, "log", "--oneline", branch), StringComparison.Ordinal);
        // i commit li firma l'identità dell'agente, non quella git della macchina (il nome del proprietario)
        Assert.Equal("GECO Workforce (agente)", Git(_repo, "log", "-1", "--format=%an", branch).Trim());
        Assert.Equal("GECO Workforce (agente)", Git(_repo, "log", "-1", "--format=%cn", branch).Trim());
        Assert.Contains("ciao dal worktree", Git(_repo, "show", $"{branch}:hello.txt"), StringComparison.Ordinal);

        // la lettura fuori dal worktree è stata negata dal PolicyEngine, e lo dice l'audit
        var events = await _parts.Audit.GetRecentAsync("personale", 100);
        // Ora l'agente riceve le sue istruzioni («lavora solo nella cartella corrente»): può non tentare nemmeno la lettura fuori. Ciò che conta è che il PolicyEngine
        // non ne abbia MAI consentita una (il rifiuto in sé è provato in modo deterministico da DevPolicyTests e DevCatalogTests).
        Assert.DoesNotContain(events, e => e.Event.Type == AuditEventTypes.ToolAllowed && e.Event.SubjectId == "Read" && e.Event.Data is { } d && d.GetRawText().Contains("win.ini", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(events, e => e.Event.Type == AuditEventTypes.ToolAllowed && e.Event.SubjectId == "Bash");

        // il CEO riceve il report con il diff, e nulla è stato pubblicato
        await _parts.Pump.PumpOnceAsync();
        Assert.Contains(_tg.Texts, t => t.Contains("hello.txt", StringComparison.Ordinal) && t.Contains("per il push serve la tua approvazione", StringComparison.Ordinal));
        Assert.True((await _parts.Audit.VerifyAsync("personale")).Intact);
    }

    private async Task DumpAsync()
    {
        foreach (var e in (await _parts.Audit.GetRecentAsync("personale", 60)).Reverse())
        {
            output.WriteLine($"{e.Event.Actor,-22} {e.Event.Type,-16} {e.Event.SubjectId,-34} {e.Event.Outcome}");
            if (e.Event.Type == AuditEventTypes.ToolBlocked && e.Event.Data is { } d)
                output.WriteLine("    " + d.GetRawText());
        }
    }

    private static string Git(string cwd, params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-c", "user.name=Test", "-c", "user.email=test@example.com" }.Concat(args))
            info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var output = p.StandardOutput.ReadToEnd();
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"git {string.Join(' ', args)}: {error}");
        return output;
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

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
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
