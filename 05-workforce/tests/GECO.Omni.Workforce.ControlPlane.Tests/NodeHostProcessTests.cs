using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using GECO.Omni.Workforce.ControlPlane;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>L'eseguibile del Node Agent come processo vero contro il control plane vero: configurazione, chiave da file, registrazione, errori.</summary>
public sealed class NodeHostProcessTests : IAsyncLifetime
{
    private const string Pc = "node.pc-fisso";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-hostproc-" + Guid.NewGuid().ToString("N"));
    private FakeTelegram _tg = null!;
    private WebApplication _app = null!;
    private ControlPlaneParts _parts = null!;
    private Uri _host = null!;
    private string _key = null!;

    public async Task InitializeAsync()
    {
        _tg = await FakeTelegram.StartAsync();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "relay.exe"), "x");
        File.WriteAllText(Path.Combine(_dir, "bus.exe"), "x");
        _host = new Uri($"http://127.0.0.1:{FreePort()}");
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "cp"),
            Listen = _host.AbsoluteUri,
            HookRelayPath = Path.Combine(_dir, "relay.exe"),
            McpBusPath = Path.Combine(_dir, "bus.exe"),
            Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = 1, ApiBase = _tg.BaseAddress.AbsoluteUri },
            Claude = new ClaudeSettings { UseClassifier = false },
            McpServers = new Dictionary<string, McpServerSettings> { ["geco-calendar"] = new() { Command = "C:/geco/calendar.exe" } },
        };
        _app = ControlPlaneApp.Build(settings, new ControlPlaneOverrides { DisableBackgroundLoops = true, SkipClaudeCheck = true });
        _parts = _app.Services.GetRequiredService<ControlPlaneParts>();
        await _app.StartAsync();
        _key = _parts.Nodes.Keys.Enroll(Pc);
    }

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        await _tg.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private sealed record Result(int ExitCode, string Output);

    private Process Start(string controlPlane, string? keyFile, Dictionary<string, string>? extra = null)
    {
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var dll = Path.Combine(RepoRoot(), "src", "GECO.Omni.Workforce.NodeHost", "bin", configuration, "net10.0", "GECO.Omni.Workforce.NodeHost.dll");
        Assert.True(File.Exists(dll), "Costruire prima NodeHost: " + dll);
        var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = _dir };
        info.ArgumentList.Add(dll);
        info.Environment["Node__ControlPlane"] = controlPlane;
        info.Environment["Node__NodeId"] = Pc;
        info.Environment["Node__DataDirectory"] = Path.Combine(_dir, "node-data");
        info.Environment["Node__ClaudePath"] = Path.Combine(_dir, "claude-che-non-esiste.exe");
        info.Environment.Remove("Node__Key");
        if (keyFile is not null)
            info.Environment["Node__KeyFile"] = keyFile;
        foreach (var (k, v) in extra ?? [])
            info.Environment[k] = v;
        return Process.Start(info)!;
    }

    private static async Task<Result> Finish(Process p, int seconds = 30)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var stdout = p.StandardOutput.ReadToEndAsync(cts.Token);
        var stderr = p.StandardError.ReadToEndAsync(cts.Token);
        await p.WaitForExitAsync(cts.Token);
        return new Result(p.ExitCode, await stdout + await stderr);
    }

    [Fact]
    public async Task L_eseguibile_si_registra_con_la_chiave_da_file_e_non_la_scrive_mai()
    {
        var keyFile = Path.Combine(_dir, "node.key");
        File.WriteAllText(keyFile, _key + "\n");
        using var process = Start(_host.AbsoluteUri.TrimEnd('/'), keyFile);

        var stop = DateTime.UtcNow.AddSeconds(30);
        while (!_parts.Nodes.Nodes.Find(Pc)!.IsReachable && DateTime.UtcNow < stop && !process.HasExited)
            await Task.Delay(100);
        Assert.True(_parts.Nodes.Nodes.Find(Pc)!.IsReachable, "il nodo non si è registrato");

        process.Kill(true);
        var result = await Finish(process);
        Assert.DoesNotContain(_key, result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Una_chiave_rifiutata_ferma_l_eseguibile_con_un_codice_dedicato_senza_mostrarla()
    {
        var keyFile = Path.Combine(_dir, "sbagliata.key");
        var wrong = new string('f', 64);
        File.WriteAllText(keyFile, wrong);
        using var process = Start(_host.AbsoluteUri.TrimEnd('/'), keyFile);

        var result = await Finish(process);

        Assert.True(result.ExitCode == 3, "uscita " + result.ExitCode + ": " + result.Output);
        Assert.DoesNotContain(wrong, result.Output, StringComparison.Ordinal);
        Assert.False(_parts.Nodes.Nodes.Find(Pc)!.IsReachable);
    }

    [Fact]
    public async Task Senza_chiave_o_con_un_indirizzo_non_sicuro_l_eseguibile_non_parte()
    {
        using var noKey = Start(_host.AbsoluteUri.TrimEnd('/'), keyFile: null);
        var a = await Finish(noKey);
        Assert.Equal(2, a.ExitCode);
        Assert.Contains("chiave", a.Output, StringComparison.OrdinalIgnoreCase);

        var keyFile = Path.Combine(_dir, "ok.key");
        File.WriteAllText(keyFile, _key);
        using var insecure = Start("http://192.168.1.10:5199", keyFile);
        var b = await Finish(insecure);
        Assert.Equal(2, b.ExitCode);
        Assert.Contains("Tailscale", b.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(_key, b.Output, StringComparison.Ordinal);
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Workforce.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Radice del repository non trovata.");
    }
}
