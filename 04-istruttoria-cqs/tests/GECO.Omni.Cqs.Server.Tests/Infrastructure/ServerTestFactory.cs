using GECO.Omni.Cqs.Server.Istruttorie;
using GECO.Omni.Cqs.Server.Sicurezza;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GECO.Omni.Cqs.Server.Tests.Infrastructure;

/// <summary>
/// Costruisce l'host reale (<c>Program.cs</c>) con: database/archivio/eventi su una cartella temporanea
/// isolata, due utenti di test in due tenant diversi (criterio 2), <see cref="IEstrattoreFactory"/>
/// sostituito con l'estrattore da ground truth (criterio 1: "istruisci con estrattore da ground truth",
/// zero chiamate al modello — stessa tecnica di <c>OrchestratoreIstruttoriaParitaTests</c>, Cqs).
/// </summary>
public sealed class ServerTestFactory : WebApplicationFactory<Program>
{
    public const string PasswordChiaro = "Password123!";
    public const string UtenteTenantA = "istruttore-a";
    public const string TenantA = "tenant-a";
    public const string UtenteTenantB = "istruttore-b";
    public const string TenantB = "tenant-b";
    public const string UtenteAmministratore = "amministratore-test";

    public string CartellaDati { get; } = Path.Combine(Path.GetTempPath(), $"cqs-server-test-{Guid.NewGuid():N}");
    public string RepoRoot { get; }

    public ServerTestFactory()
    {
        RepoRoot = TrovaRadiceRepo(AppContext.BaseDirectory);
        Directory.CreateDirectory(CartellaDati);

        var hashPassword = PasswordHasherPoc.CalcolaHash(PasswordChiaro);

        // Il resto di Program.cs legge `builder.Configuration` PRIMA di Build() (stringa di
        // connessione, percorso archivio, utenti) — WebApplicationFactory inietta le sue sostituzioni
        // solo al momento di Build(), troppo tardi per quelle letture. Le variabili d'ambiente, invece,
        // sono già nella configurazione fin da `WebApplication.CreateBuilder(args)`: stesso processo,
        // stesso ambiente, l'unico canale d'override affidabile qui.
        Environment.SetEnvironmentVariable("GECOOmniServer__DbConnectionString", $"Data Source={Path.Combine(CartellaDati, "test.db")}");
        Environment.SetEnvironmentVariable("GECOOmniServer__ArchivioDocumenti", Path.Combine(CartellaDati, "archivio"));
        Environment.SetEnvironmentVariable("GECOOmniServer__EventiEsecuzioneDb", Path.Combine(CartellaDati, "eventi.db"));
        // F3.5: senza questo, ogni ServerTestFactory (in ogni run) condividerebbe lo STESSO audit.db
        // alla radice del repository (ServerOptions.AuditDb è un percorso relativo combinato con
        // repoRoot, non con CartellaDati) — stesso principio di isolamento delle altre tre righe sopra.
        Environment.SetEnvironmentVariable("GECOOmniServer__AuditDb", Path.Combine(CartellaDati, "audit.db"));
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__ChiaveFirmaJwt", "chiave-di-test-64-caratteri-non-usata-mai-in-produzione-01234567");
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__0__NomeUtente", UtenteTenantA);
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__0__HashPassword", hashPassword);
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__0__Ruolo", RuoloValori.Istruttore);
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__0__TenantId", TenantA);
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__1__NomeUtente", UtenteTenantB);
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__1__HashPassword", hashPassword);
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__1__Ruolo", RuoloValori.Istruttore);
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__1__TenantId", TenantB);
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__2__NomeUtente", UtenteAmministratore);
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__2__HashPassword", hashPassword);
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__2__Ruolo", RuoloValori.Amministratore);
        Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__Utenti__2__TenantId", TenantA);
    }

    /// <summary>Conta le chiamate a <see cref="IEstrattoreFactory.Crea"/> — F3.3, per dimostrare che un ricalcolo non ne fa nessuna.</summary>
    public ContandoEstrattoreFactory ContatoreEstrattore { get; } = new(new GroundTruthEstrattoreFactory());

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development"); // dettaglio delle eccezioni nella risposta — solo per diagnosticare i test, mai in produzione
        builder.ConfigureServices(services =>
        {
            // Estrattore da ground truth (zero LLM) al posto di quello reale — criterio di accettazione 1.
            services.RemoveAll<IEstrattoreFactory>();
            services.AddSingleton<IEstrattoreFactory>(ContatoreEstrattore);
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
