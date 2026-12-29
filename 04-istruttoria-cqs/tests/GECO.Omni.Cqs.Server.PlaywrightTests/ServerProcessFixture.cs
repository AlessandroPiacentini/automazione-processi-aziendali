using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using GECO.Omni.Cqs.Server.Sicurezza;
using Xunit;

namespace GECO.Omni.Cqs.Server.PlaywrightTests;

/// <summary>
/// Avvia l'host REALE del prodotto (<c>GECO.Omni.Cqs.Server.dll</c> compilato, non
/// <c>WebApplicationFactory</c>) come processo standalone su Kestrel/una porta reale — stessa
/// architettura provata delle demo (<c>scripts/avvia-demo.ps1</c>). Necessario perché un browser
/// reale (Playwright) non può parlare con il <c>TestServer</c> in-memory che
/// <c>WebApplicationFactory</c> usa di default, e perché — bug/limite ambientale reale trovato in
/// questo WP (F3.11) — <c>WebApplicationFactory</c> configurata con <c>UseKestrel()</c> su una porta
/// reale si bloccava indefinitamente in questo ambiente dopo ripetuti tentativi (causa non
/// determinata, dichiarata non risolta, vedi <c>strumenti-temp/rapporto-F3.11.md</c>).
///
/// Nessun estrattore da ground truth qui (quello è collegato solo dentro
/// <c>WebApplicationFactory</c>, come sostituzione di <c>IEstrattoreFactory</c> nel container DI di
/// un host in-memory — un processo standalone non lo espone). L'host parte quindi con
/// <c>GECOOmniServer:Llm:ApiKey</c> vuoto: sufficiente per login/creazione pratica (questa suite), non
/// per un'estrazione reale — quella resta provata dal percorso di verifica MANUALE con schermate
/// (criterio di accettazione F3.11), non da qui.
/// </summary>
public sealed class ServerProcessFixture : IAsyncLifetime
{
    private Process? _processo;
    public string BaseUrl { get; private set; } = "";
    public string CartellaDati { get; } = Path.Combine(Path.GetTempPath(), $"cqs-server-playwright-{Guid.NewGuid():N}");

    public const string Utente = "istruttore-a";
    public const string Password = "Password123!";

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(CartellaDati);
        var repoRoot = TrovaRadiceRepo(AppContext.BaseDirectory);
        var dllServer = Path.Combine(repoRoot, "src", "GECO.Omni.Cqs.Server", "bin", "Release", "net10.0", "GECO.Omni.Cqs.Server.dll");
        if (!File.Exists(dllServer))
            throw new InvalidOperationException($"'{dllServer}' non trovato — compilare GECO.Omni.Cqs.Server in Release prima di questa suite (dotnet build -c Release).");

        var porta = TrovaPortaLibera();
        BaseUrl = $"http://localhost:{porta}";
        var hash = PasswordHasherPoc.CalcolaHash(Password);

        var avvio = new ProcessStartInfo("dotnet", $"\"{dllServer}\"")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(dllServer),
        };
        // "Development": senza questo, gli asset statici (wwwroot/) rispondono 404 — con
        // Microsoft.NET.Sdk.Web e un `dotnet build` (non `publish`), i file di wwwroot sono serviti
        // dal manifest "static web assets" legato all'ambiente Development, non copiati in bin/wwwroot
        // (bug/comportamento reale trovato scrivendo questa fixture: la stessa distinzione già nota e
        // sfruttata nel percorso di verifica manuale, ServaAvviaHostRealeTemp.cs/avvia-demo.ps1).
        avvio.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        avvio.Environment["ASPNETCORE_URLS"] = BaseUrl;
        avvio.Environment["GECOOmniServer__DbConnectionString"] = $"Data Source={Path.Combine(CartellaDati, "cqs-server.db")}";
        avvio.Environment["GECOOmniServer__ArchivioDocumenti"] = Path.Combine(CartellaDati, "archivio");
        avvio.Environment["GECOOmniServer__EventiEsecuzioneDb"] = Path.Combine(CartellaDati, "eventi.db");
        avvio.Environment["GECOOmniServer__AuditDb"] = Path.Combine(CartellaDati, "audit.db");
        avvio.Environment["GECOOmniServer__Autenticazione__ChiaveFirmaJwt"] = "chiave-playwright-64-caratteri-non-usata-mai-in-produzione-012345";
        avvio.Environment["GECOOmniServer__Autenticazione__Utenti__0__NomeUtente"] = Utente;
        avvio.Environment["GECOOmniServer__Autenticazione__Utenti__0__HashPassword"] = hash;
        avvio.Environment["GECOOmniServer__Autenticazione__Utenti__0__Ruolo"] = RuoloValori.Istruttore;
        avvio.Environment["GECOOmniServer__Autenticazione__Utenti__0__TenantId"] = "tenant-playwright";

        _processo = Process.Start(avvio) ?? throw new InvalidOperationException("Avvio del processo del server fallito.");

        using var client = new HttpClient();
        var scadenza = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        Exception? ultimoErrore = null;
        while (DateTime.UtcNow < scadenza)
        {
            if (_processo.HasExited)
                throw new InvalidOperationException($"Il processo del server è terminato prematuramente (exit code {_processo.ExitCode}) — stderr: {await _processo.StandardError.ReadToEndAsync()}");
            try
            {
                var risposta = await client.GetAsync($"{BaseUrl}/health/ready");
                if (risposta.IsSuccessStatusCode)
                    return;
            }
            catch (Exception e)
            {
                ultimoErrore = e;
            }
            await Task.Delay(300);
        }
        throw new TimeoutException($"Il server non ha risposto su {BaseUrl}/health/ready entro il timeout.", ultimoErrore);
    }

    public Task DisposeAsync()
    {
        // Termina SOLO il processo che questa fixture ha avviato, per il suo PID esatto — mai un
        // Get-Process/Stop-Process generico su un nome di processo condiviso (incidente reale evitato
        // in questo stesso WP: un kill non scoperto per nome ha fermato anche le demo v1/v2 congelate).
        try
        {
            if (_processo is { HasExited: false })
                _processo.Kill(entireProcessTree: true);
        }
        catch { /* già terminato — nulla da fare */ }
        finally
        {
            _processo?.Dispose();
            try { Directory.Delete(CartellaDati, recursive: true); } catch { /* best-effort */ }
        }
        return Task.CompletedTask;
    }

    private static int TrovaPortaLibera()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var porta = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return porta;
    }

    private static string TrovaRadiceRepo(string partenza)
    {
        var dir = new DirectoryInfo(partenza);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Radice del repository non trovata (GECO.Omni.Cqs.slnx non incontrato risalendo da " + partenza + ").");
    }
}
