using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>
/// Gli script di installazione (avvio automatico all'accesso). Quelli reali registrano un'attività pianificata con un nome di PROVA e la tolgono subito, anche se il test fallisce;
/// non toccano l'installazione vera dell'utente. Solo Windows.
/// </summary>
public sealed class InstallScriptTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-install-" + Guid.NewGuid().ToString("N"));
    private readonly string _taskName = "GECO Workforce PROVA " + Guid.NewGuid().ToString("N")[..8];

    public InstallScriptTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
        {
            Ps($"if (Get-ScheduledTask -TaskName '{_taskName}' -ErrorAction SilentlyContinue) {{ Unregister-ScheduledTask -TaskName '{_taskName}' -Confirm:$false }}");
            Ps($"foreach ($n in 'GECO Workforce Node (node.prova-installazione)') {{ if (Get-ScheduledTask -TaskName $n -ErrorAction SilentlyContinue) {{ Unregister-ScheduledTask -TaskName $n -Confirm:$false }} }}");
        }
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static (int Exit, string Output) Ps(string command)
    {
        var info = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-ExecutionPolicy");
        info.ArgumentList.Add("Bypass");
        info.ArgumentList.Add("-Command");
        info.ArgumentList.Add(command);
        using var p = Process.Start(info)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        p.WaitForExit();
        return (p.ExitCode, stdout.Result + stderr.Result);
    }

    private static string Output(string project)
    {
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Workforce.slnx")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", project, "bin", configuration, "net10.0");
    }

    [Fact]
    public void Il_token_del_bot_si_legge_da_un_file_e_il_valore_non_compare_mai_negli_errori()
    {
        var file = Path.Combine(_dir, "bot.token");
        File.WriteAllText(file, "123456789:TOKEN-DI-PROVA-molto-segreto\n");
        var settings = new WorkforceSettings { Telegram = new TelegramSettings { BotTokenFile = file, CeoUserId = 1 } };

        settings.ResolveSecrets();

        Assert.Equal("123456789:TOKEN-DI-PROVA-molto-segreto", settings.Telegram.BotToken); // senza il ritorno a capo
        Assert.DoesNotContain(settings.Validate(), e => e.Contains("token", StringComparison.OrdinalIgnoreCase));

        var missing = new WorkforceSettings { Telegram = new TelegramSettings { BotTokenFile = Path.Combine(_dir, "non-esiste"), CeoUserId = 1 } };
        missing.ResolveSecrets();
        Assert.Null(missing.Telegram.BotToken);
        Assert.Contains(missing.Validate(), e => e.Contains("token", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(string.Join('\n', missing.Validate()), "TOKEN-DI-PROVA", StringComparison.Ordinal);

        // la variabile d'ambiente ha la precedenza sul file
        var both = new WorkforceSettings { Telegram = new TelegramSettings { BotToken = "da-ambiente", BotTokenFile = file, CeoUserId = 1 } };
        both.ResolveSecrets();
        Assert.Equal("da-ambiente", both.Telegram.BotToken);
    }

    [Fact]
    public void Il_control_plane_in_simulazione_non_tocca_nulla_e_rifiuta_una_configurazione_incompleta()
    {
        if (!OperatingSystem.IsWindows()) return;
        var script = Path.Combine(Output("GECO.Omni.Workforce.ControlPlane"), "install-controlplane.ps1");
        Assert.True(File.Exists(script), "lo script deve essere copiato accanto al control plane");
        var install = Path.Combine(_dir, "cp");

        var dry = Ps($"& '{script}' -CeoUserId 123456789 -InstallDir '{install}' -BotTokenFile '{Path.Combine(_dir, "t.token")}' -BotToken 'token-finto' -TaskName '{_taskName}' -DryRun");
        Assert.Equal(0, dry.Exit);
        Assert.Contains("simulazione", dry.Output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(install));
        Assert.False(File.Exists(Path.Combine(_dir, "t.token")));
        Assert.DoesNotContain("token-finto", dry.Output, StringComparison.Ordinal);
        Assert.Equal("", Ps($"(Get-ScheduledTask -TaskName '{_taskName}' -ErrorAction SilentlyContinue).TaskName").Output.Trim());

        var noCeo = Ps($"& '{script}' -InstallDir '{install}' -TaskName '{_taskName}' -DryRun");
        Assert.NotEqual(0, noCeo.Exit);
        Assert.Contains("CeoUserId", noCeo.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Installazione_reale_del_control_plane_poi_rimossa_con_il_token_in_un_file_protetto_e_mai_nella_configurazione()
    {
        if (!OperatingSystem.IsWindows()) return;
        var script = Path.Combine(Output("GECO.Omni.Workforce.ControlPlane"), "install-controlplane.ps1");
        var install = Path.Combine(_dir, "cp");
        var tokenFile = Path.Combine(_dir, "bot.token");
        const string secret = "123456789:SEGRETO-DI-PROVA-0123456789abcdef";

        var run = Ps($"& '{script}' -SourceDir '{Output("GECO.Omni.Workforce.ControlPlane")}' -CeoUserId 123456789 -InstallDir '{install}' -BotTokenFile '{tokenFile}' -BotToken '{secret}' -TaskName '{_taskName}' -UseScheduler -Tailscale -NoStart");

        Assert.True(run.Exit == 0, run.Output);
        Assert.DoesNotContain(secret, run.Output, StringComparison.Ordinal);
        // configurazione: tutto tranne il token, che è solo indicato per file
        var config = File.ReadAllText(Path.Combine(install, "appsettings.Local.json"));
        Assert.DoesNotContain(secret, config, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(config.TrimStart('﻿'));
        var w = doc.RootElement.GetProperty("Workforce");
        Assert.Equal(123456789, w.GetProperty("Telegram").GetProperty("CeoUserId").GetInt64());
        Assert.Equal(tokenFile, w.GetProperty("Telegram").GetProperty("BotTokenFile").GetString());
        Assert.True(w.GetProperty("UseScheduler").GetBoolean());
        Assert.True(w.GetProperty("Tailscale").GetProperty("Enabled").GetBoolean());
        // il token sta in un file leggibile solo dall'utente (nessun gruppo né «Everyone»)
        Assert.Equal(secret, File.ReadAllText(tokenFile));
        var acl = Ps($"(Get-Acl '{tokenFile}').Access | ForEach-Object {{ $_.IdentityReference.Value }}").Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Single(acl.Distinct(StringComparer.OrdinalIgnoreCase));
        Assert.EndsWith(Environment.UserName, acl[0], StringComparison.OrdinalIgnoreCase);
        // l'attività esiste, parte all'accesso, si rilancia da sola e punta alla copia installata
        var task = Ps($"$t = Get-ScheduledTask -TaskName '{_taskName}'; $t.Actions[0].Arguments; $t.Triggers[0].CimClass.CimClassName; $t.Settings.RestartCount").Output;
        Assert.Contains(Path.Combine(install, "GECO.Omni.Workforce.ControlPlane.exe"), task, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MSFT_TaskLogonTrigger", task, StringComparison.Ordinal);
        Assert.Contains("999", task, StringComparison.Ordinal);
        // gli strumenti degli agenti sono stati copiati
        Assert.True(Directory.Exists(Path.Combine(install, "tools", "hookrelay")));
        Assert.True(Directory.Exists(Path.Combine(install, "tools", "geco-bus")));

        var remove = Ps($"& '{script}' -TaskName '{_taskName}' -Uninstall");
        Assert.Equal(0, remove.Exit);
        Assert.Equal("", Ps($"(Get-ScheduledTask -TaskName '{_taskName}' -ErrorAction SilentlyContinue).TaskName").Output.Trim());
        Assert.True(File.Exists(tokenFile)); // togliere l'avvio automatico non cancella il token né i dati
    }

    [Fact]
    public void Il_nodo_in_simulazione_rifiuta_un_indirizzo_in_chiaro_e_installazione_reale_poi_rimossa()
    {
        if (!OperatingSystem.IsWindows()) return;
        var output = Output("GECO.Omni.Workforce.NodeHost");
        var script = Path.Combine(output, "install-node.ps1");
        Assert.True(File.Exists(script) && File.Exists(Path.Combine(output, "geco-node.service")), "gli script devono essere copiati accanto all'host");

        var insecure = Ps($"& '{script}' -NodeId node.prova-installazione -SourceDir '{output}' -ControlPlane http://192.168.1.10:5199 -InstallDir '{Path.Combine(_dir, "n1")}' -DryRun");
        Assert.NotEqual(0, insecure.Exit);
        Assert.Contains("https", insecure.Output, StringComparison.Ordinal);

        // via Tailscale http è ammesso (il traffico è cifrato da WireGuard)
        var tailnet = Ps($"& '{script}' -NodeId node.prova-installazione -SourceDir '{output}' -ControlPlane http://100.64.10.20:5199 -InstallDir '{Path.Combine(_dir, "n2")}' -DryRun");
        Assert.True(tailnet.Exit == 0, tailnet.Output);
    }
}
