using System.Collections.Concurrent;
using GECO.Omni.Cqs.Server.Istruttorie;
using GECO.Omni.Cqs.Server.Sicurezza;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Cqs.Server.Tests.Infrastructure;

/// <summary>Cattura ogni messaggio di log formattato (ADR-14: usato per verificare che nessun valore estratto o nominativo ci finisca dentro).</summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<string> MessaggiCatturati { get; } = new();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(this);
    public void Dispose() { }

    private sealed class CapturingLogger(CapturingLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            provider.MessaggiCatturati.Enqueue(formatter(state, exception));
            if (exception is not null)
                provider.MessaggiCatturati.Enqueue(exception.ToString());
        }
    }
}

/// <summary>Variante di <see cref="ServerTestFactory"/> con un <see cref="CapturingLoggerProvider"/> aggiuntivo — criterio di accettazione 4 (ADR-14).</summary>
public sealed class LoggingCapturingServerTestFactory : WebApplicationFactory<Program>
{
    public const string Utente = "istruttore-log-test";
    public const string Tenant = "tenant-log-test";
    public const string Password = "Password123!";

    public CapturingLoggerProvider Logger { get; } = new();
    public string CartellaDati { get; } = Path.Combine(Path.GetTempPath(), $"cqs-server-log-test-{Guid.NewGuid():N}");
    public string RepoRoot { get; }

    public LoggingCapturingServerTestFactory()
    {
        RepoRoot = TrovaRadiceRepo(AppContext.BaseDirectory);
        Directory.CreateDirectory(CartellaDati);

        var hashPassword = PasswordHasherPoc.CalcolaHash(Password);
        Environment.SetEnvironmentVariable("GECOOmniServer__DbConnectionString", $"Data Source={Path.Combine(CartellaDati, "test.db")}");
        Environment.SetEnvironmentVariable("GECOOmniServer__ArchivioDocumenti", Path.Combine(CartellaDati, "archivio"));
        Environment.SetEnvironmentVariable("GECOOmniServer__EventiEsecuzioneDb", Path.Combine(CartellaDati, "eventi.db"));
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__ChiaveFirmaJwt", "chiave-di-test-64-caratteri-non-usata-mai-in-produzione-01234567");
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__0__NomeUtente", Utente);
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__0__HashPassword", hashPassword);
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__0__Ruolo", RuoloValori.Istruttore);
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__0__TenantId", Tenant);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEstrattoreFactory>();
            services.AddSingleton<IEstrattoreFactory, GroundTruthEstrattoreFactory>();
        });
        builder.ConfigureLogging(logging =>
        {
            logging.AddProvider(Logger);
            // Un filtro esplicito a 3 argomenti (provider, categoria, livello) batte le regole di
            // appsettings.json (Default: Warning) — SetMinimumLevel da solo non sempre vince contro
            // regole già caricate da configurazione, questo sì (è l'ultimo registrato, catch-all).
            logging.AddFilter((_, _, level) => level >= LogLevel.Information);
        });
    }

    private static string TrovaRadiceRepo(string partenza)
    {
        var dir = new DirectoryInfo(partenza);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Radice del repository non trovata.");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(CartellaDati))
        {
            try { Directory.Delete(CartellaDati, recursive: true); }
            catch { /* pulizia best-effort */ }
        }
    }
}
