using System.Threading.RateLimiting;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Infrastructure;
using GECO.Corso.Infrastructure.Content;
using GECO.Corso.Infrastructure.Mailing;
using GECO.Corso.Infrastructure.Persistence;
using GECO.Corso.Infrastructure.Seeding;
using GECO.Corso.Infrastructure.Services;
using GECO.Corso.Infrastructure.Video;
using GECO.Corso.Web.Billing;
using GECO.Corso.Web.Components;
using GECO.Corso.Web.Endpoints;
using GECO.Corso.Web.Security;
using GECO.Corso.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Serilog;
using Serilog.Events;

var builder = WebApplication.CreateBuilder(args);

// Nomi delle variabili d'ambiente → chiavi di configurazione.
void Env(string key, string env)
{
    var v = Environment.GetEnvironmentVariable(env);
    if (!string.IsNullOrWhiteSpace(v)) builder.Configuration[key] = v;
}
Env("Corso:BaseUrl", "CORSO_BASE_URL");
Env("Corso:AdminEmail", "ADMIN_EMAIL");
Env("Corso:VideoRoot", "CORSO_VIDEO_ROOT");
Env("Corso:AllegatiRoot", "CORSO_ALLEGATI_ROOT");
Env("Corso:LavoroRoot", "CORSO_LAVORO_ROOT");
Env("VideoToken:Key", "VIDEO_TOKEN_KEY");
Env("Stripe:Enabled", "STRIPE_ENABLED");
Env("Stripe:SecretKey", "STRIPE_SECRET_KEY");
Env("Stripe:WebhookSecret", "STRIPE_WEBHOOK_SECRET");
Env("Stripe:Prices:Base", "STRIPE_PRICE_BASE");
Env("Stripe:Prices:Avanzato", "STRIPE_PRICE_AVANZATO");
Env("Stripe:Prices:Pro", "STRIPE_PRICE_PRO");
Env("Smtp:Host", "SMTP_HOST");
Env("Smtp:Port", "SMTP_PORT");
Env("Smtp:User", "SMTP_USER");
Env("Smtp:Password", "SMTP_PASSWORD");
Env("Smtp:FromAddress", "SMTP_FROM_ADDRESS");
Env("Smtp:FromName", "SMTP_FROM_NAME");

// Log su file con rotazione; in sviluppo anche su console. Nei log: id utente, mai email, token o link.
builder.Host.UseSerilog((ctx, cfg) =>
{
    cfg.MinimumLevel.Information()
       .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
       .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
       .WriteTo.File(
           path: ctx.Configuration["Logging:Directory"] is { Length: > 0 } d ? Path.Combine(d, "corso-.log") : "logs/corso-.log",
           rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30,
           fileSizeLimitBytes: 20 * 1024 * 1024, rollOnFileSizeLimit: true);
    if (ctx.HostingEnvironment.IsDevelopment()) cfg.WriteTo.Console();
});

var cs = builder.Configuration.GetConnectionString("CorsoDb") ?? "Data Source=data/corso.db;Default Timeout=30";
builder.Services.AddCorsoPersistence(cs);

builder.Services.Configure<CorsoOptions>(builder.Configuration.GetSection(CorsoOptions.Section));
builder.Services.Configure<VideoTokenOptions>(builder.Configuration.GetSection(VideoTokenOptions.Section));
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection(SmtpOptions.Section));
builder.Services.AddSingleton(TimeProvider.System);

// Pagamenti Stripe + Klarna. Senza chiavi l'app parte lo stesso, senza pagamenti.
builder.Services.Configure<StripeOptions>(builder.Configuration.GetSection(StripeOptions.Section));
builder.Services.Configure<ConsulenzaOptions>(builder.Configuration.GetSection(ConsulenzaOptions.Section));
builder.Services.Configure<StarterOptions>(builder.Configuration.GetSection(StarterOptions.Section));
builder.Services.AddSingleton<LinkFirmatoService>();
var stripeOpts = builder.Configuration.GetSection(StripeOptions.Section).Get<StripeOptions>() ?? new StripeOptions();
stripeOpts.Validate(); // rifiuta le chiavi live
if (stripeOpts.Enabled && !string.IsNullOrWhiteSpace(stripeOpts.SecretKey))
    builder.Services.AddScoped<IBillingService, StripeService>();
else
    builder.Services.AddScoped<IBillingService, DisabledBillingService>();
builder.Services.AddSingleton<IStripeClientFactory, DefaultStripeClientFactory>();
builder.Services.AddScoped<IStripePaymentLookup, StripePaymentLookup>();
builder.Services.AddScoped<IStripeAbbonamenti, StripeAbbonamenti>();
builder.Services.AddScoped<TentativiRegistro>();
builder.Services.AddScoped<StripeStorico>();
builder.Services.AddScoped<StripeWebhookHandler>();

// Fatture emesse in automatico su GECO.Fatturazione, una per pagamento incassato (spento finché non è configurato).
builder.Services.Configure<GECO.Corso.Web.Billing.Fatturazione.FatturazioneOptions>(builder.Configuration.GetSection(GECO.Corso.Web.Billing.Fatturazione.FatturazioneOptions.Section));
builder.Services.AddHttpClient<GECO.Corso.Web.Billing.Fatturazione.IFatturazioneClient, GECO.Corso.Web.Billing.Fatturazione.FatturazioneClient>(c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddScoped<GECO.Corso.Web.Billing.Fatturazione.IDatiClienteStripe, GECO.Corso.Web.Billing.Fatturazione.DatiClienteStripeLookup>();
builder.Services.AddScoped<GECO.Corso.Web.Billing.Fatturazione.FatturaEmissioneService>();
builder.Services.AddHostedService<GECO.Corso.Web.Billing.Fatturazione.FatturaEmissioneWorker>();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<VideoTokenService>();
builder.Services.AddScoped<RateSbloccoService>();
builder.Services.AddScoped<TestService>();
builder.Services.AddScoped<AttestatoService>();
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
builder.Services.AddScoped<CreditoRateService>();
builder.Services.AddScoped<SaldoService>();
builder.Services.AddScoped<LessonAccessService>();
builder.Services.AddScoped<ImportService>();
builder.Services.AddScoped<PosterService>();

// Gestione contenuti dal pannello: moduli, lezioni, allegati, caricamento e conversione dei video.
builder.Services.AddSingleton<PercorsiLezione>();
builder.Services.AddSingleton<IMediaTools, MediaTools>();
builder.Services.AddSingleton<ContenutiService>();
builder.Services.AddSingleton<ConversioneService>();
builder.Services.AddHostedService<ConversioneWorker>();
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<OffertaService>();
builder.Services.AddScoped<AdminService>();
builder.Services.AddCorsoServices();

if (builder.Configuration.GetSection(SmtpOptions.Section).Get<SmtpOptions>() is { Configured: true })
    builder.Services.AddScoped<IMailSender, SmtpMailSender>();
else
    builder.Services.AddScoped<IMailSender, LogOnlyMailSender>();

// Le chiavi di protezione dati DEVONO stare su un volume: altrimenti ogni deploy invalida cookie, inviti e reset.
var dp = builder.Services.AddDataProtection().SetApplicationName("GECO.Corso");
if (Environment.GetEnvironmentVariable("DATA_PROTECTION_KEY_PATH") is { Length: > 0 } keyPath)
    dp.PersistKeysToFileSystem(new DirectoryInfo(keyPath));

builder.Services.AddIdentity<Studente, IdentityRole<Guid>>(o =>
    {
        o.Password.RequiredLength = 10;
        o.Password.RequireDigit = false;
        o.Password.RequireLowercase = false;
        o.Password.RequireUppercase = false;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        o.Lockout.AllowedForNewUsers = true;
        o.User.RequireUniqueEmail = true;
        o.SignIn.RequireConfirmedEmail = true;
    })
    .AddEntityFrameworkStores<CorsoDbContext>()
    .AddDefaultTokenProviders()
    .AddTokenProvider<InvitoTokenProvider>(InviteService.ProviderInvito);

builder.Services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(2)); // reset password
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));

builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = ".GECO.Corso";
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.ExpireTimeSpan = TimeSpan.FromDays(14);
    o.SlidingExpiration = true;
    o.LoginPath = "/accedi";
    o.AccessDeniedPath = "/accesso-negato";
    // Video, allegati e API non sono pagine: 401/403 invece del redirect.
    o.Events.OnRedirectToLogin = c =>
    {
        if (SecurityHeaders.IsNonPage(c.Request.Path)) c.Response.StatusCode = StatusCodes.Status401Unauthorized;
        else c.Response.Redirect(c.RedirectUri);
        return Task.CompletedTask;
    };
    o.Events.OnRedirectToAccessDenied = c =>
    {
        if (SecurityHeaders.IsNonPage(c.Request.Path)) c.Response.StatusCode = StatusCodes.Status403Forbidden;
        else c.Response.Redirect(c.RedirectUri);
        return Task.CompletedTask;
    };
});

builder.Services.AddAuthorization(o =>
{
    o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
    o.AddPolicy("Admin", p => p.RequireAuthenticatedUser().RequireRole(AdminSeeder.RuoloAdmin));
});
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<AuthenticationStateProvider, RevalidatingAuthenticationStateProvider>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddAntiforgery(o => o.HeaderName = "X-CSRF-TOKEN");

var limiteLogin = builder.Configuration.GetValue("RateLimit:LoginPerMinute", 10);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
    {
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
        // ogni visita a questi link crea una sessione su Stripe: 12 ogni 5 minuti per IP bastano a un cliente vero
        if (HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path.Value is { } g && (g.StartsWith("/acquista/", StringComparison.OrdinalIgnoreCase) || g.StartsWith("/passa-a/", StringComparison.OrdinalIgnoreCase) || g.StartsWith("/ordine/", StringComparison.OrdinalIgnoreCase)))
            return RateLimitPartition.GetFixedWindowLimiter($"checkout:{ip}", _ => Finestra(12, TimeSpan.FromMinutes(5)));
        if (!HttpMethods.IsPost(ctx.Request.Method)) return RateLimitPartition.GetNoLimiter("get");
        var path = ctx.Request.Path.Value?.TrimEnd('/') ?? "";
        return path switch
        {
            "/accedi" => RateLimitPartition.GetFixedWindowLimiter($"login:{ip}", _ => Finestra(limiteLogin, TimeSpan.FromMinutes(1))),
            "/password-dimenticata" => RateLimitPartition.GetFixedWindowLimiter($"forgot:{ip}", _ => Finestra(5, TimeSpan.FromMinutes(15))),
            "/reimposta-password" => RateLimitPartition.GetFixedWindowLimiter($"reset:{ip}", _ => Finestra(5, TimeSpan.FromMinutes(15))),
            "/api/telemetria" => RateLimitPartition.GetFixedWindowLimiter($"tel:{ip}", _ => Finestra(240, TimeSpan.FromMinutes(1))),
            "/invito" => RateLimitPartition.GetFixedWindowLimiter($"invito:{ip}", _ => Finestra(10, TimeSpan.FromMinutes(15))),
            _ => RateLimitPartition.GetNoLimiter("other"),
        };
    });
});
static FixedWindowRateLimiterOptions Finestra(int n, TimeSpan w) => new() { PermitLimit = n, Window = w, QueueLimit = 0 };

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    // Caddy termina il TLS; Kestrel è raggiungibile solo dalla rete Docker.
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.Services.AddRazorComponents().AddInteractiveServerComponents();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    // Fallisce subito se VIDEO_TOKEN_KEY manca o è corta.
    _ = app.Services.GetRequiredService<VideoTokenService>();
}

if (app.Configuration.GetValue("Database:AutoMigrate", true))
{
    await app.Services.MigrateCorsoDatabaseAsync();
    await using (var scope = app.Services.CreateAsyncScope())
        await CatalogoSeed.SeedAsync(scope.ServiceProvider.GetRequiredService<CorsoDbContext>());
    await AdminSeeder.SeedAsync(app.Services);
    if (app.Environment.IsDevelopment() && app.Configuration.GetValue("Dev:SeedDemo", false))
        await DevSeed.RunAsync(app.Services);
}

// Comando di servizio: `dotnet GECO.Corso.Web.dll --import-lezioni` registra nel catalogo le lezioni già caricate sul server
// (come Admin → Importa → Applica, senza pubblicare nulla) ed esce senza avviare il sito.
if (args.Contains("--import-lezioni"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var import = scope.ServiceProvider.GetRequiredService<ImportService>();
    var scan = await import.ScanAsync();
    var fatte = await import.ApplyAsync(scan.Where(r => r.Stato is StatoImport.Nuova or StatoImport.Aggiornata).Select(r => r.Numero));
    foreach (var r in scan) Console.WriteLine($"{r.Numero,-5} {r.Stato,-10} {r.Dettaglio}");
    Console.WriteLine($"Importate {fatte.Count(r => r.Stato is StatoImport.Nuova or StatoImport.Aggiornata)} lezioni su {scan.Count} trovate. Nessuna è stata pubblicata.");
    return;
}

// Storico dei pagamenti non riusciti: `dotnet GECO.Corso.Web.dll --importa-stripe-falliti [giorni]` (default 365) legge da Stripe
// le sessioni scadute e gli addebiti rifiutati del corso. Si può ripetere senza doppioni. Esce senza avviare il sito.
if (args.Contains("--importa-stripe-falliti"))
{
    var i = Array.IndexOf(args, "--importa-stripe-falliti");
    var giorni = i + 1 < args.Length && int.TryParse(args[i + 1], out var g) ? g : 365;
    await using var scope = app.Services.CreateAsyncScope();
    var r = await scope.ServiceProvider.GetRequiredService<StripeStorico>().ImportaAsync(giorni);
    Console.WriteLine($"Ultimi {giorni} giorni: abbandoni nuovi {r.Abbandoni}, rifiuti nuovi {r.Rifiuti}, già presenti {r.GiaPresenti}, di altre app ignorati {r.AltreApp}.");
    return;
}

// Test delle lezioni: `dotnet GECO.Corso.Web.dll --importa-test` carica domande e competenze incluse nell'app.
// Aggiunge solo ciò che manca (le correzioni dell'admin restano). Esce senza avviare il sito.
if (args.Contains("--importa-test"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var (lezioni, domande, mancanti) = await GECO.Corso.Infrastructure.Seeding.ImportaTest.EseguiAsync(scope.ServiceProvider.GetRequiredService<CorsoDbContext>());
    Console.WriteLine($"Test importati: {lezioni} lezioni, {domande} domande." + (mancanti.Count > 0 ? $" Lezioni non trovate: {string.Join(", ", mancanti)}." : ""));
    return;
}

// Controllo del PDF dell'attestato sul server (font e librerie): `--prova-attestato <file.pdf>` ne genera uno di esempio.
if (args.Contains("--prova-attestato"))
{
    var destinazione = args[Array.IndexOf(args, "--prova-attestato") + 1];
    var esempio = new GECO.Corso.Domain.Entities.Attestato
    {
        Nome = "Nome Cognome di prova", Codice = "PROVA-PROVA", Piano = GECO.Corso.Domain.Enums.Piano.Avanzato, EmessoIl = DateTime.UtcNow,
        Competenze = GECO.Corso.Infrastructure.Seeding.ImportaTest.Sorgente().GroupBy(x => x.Key.Split('.')[0])
            .Select(g => new GECO.Corso.Domain.Entities.CompetenzeModulo("Modulo " + g.Key, g.SelectMany(x => x.Value.Competenze).ToList())).ToList(),
    };
    await File.WriteAllBytesAsync(destinazione, AttestatoPdf.Genera(esempio, "https://corso.example.com/verifica/PROVA-PROVA"));
    Console.WriteLine($"Scritto {destinazione}");
    return;
}

// Struttura del corso al 23/11/2026: `dotnet GECO.Corso.Web.dll --allinea-catalogo --dry-run` mostra cosa farebbe,
// senza `--dry-run` lo applica. Si può ripetere: la seconda volta non cambia nulla. Esce senza avviare il sito.
if (args.Contains("--allinea-catalogo"))
{
    var anteprima = args.Contains("--dry-run");
    var passi = await app.Services.GetRequiredService<GECO.Corso.Infrastructure.Seeding.AllineamentoCatalogo>().EseguiAsync(anteprima);
    Console.WriteLine(anteprima ? "ANTEPRIMA (nessuna modifica):" : "ALLINEAMENTO:");
    foreach (var p in passi) Console.WriteLine($"  [{(p.Applicato ? "fatto" : anteprima ? "previsto" : "non fatto")}] {p.Azione}: {p.Dettaglio}");
    if (passi.Count == 0) Console.WriteLine("  Il catalogo è già allineato: niente da fare.");
    return;
}

// Account di prova: `dotnet GECO.Corso.Web.dll --crea-utente <email> "<Nome>" <base|avanzato|pro>` crea (o aggiorna) uno studente
// già attivo, con email confermata e una password casuale, che stampa UNA volta su una riga `PASSWORD=...`.
// L'account è marcato "interno": le statistiche lo escludono di default. Esce senza avviare il sito.
if (args.Contains("--crea-utente"))
{
    var i = Array.IndexOf(args, "--crea-utente");
    if (args.Length < i + 4 || !GECO.Corso.Web.Billing.PianoSlug.TryParse(args[i + 3], out var pianoNuovo))
    {
        Console.Error.WriteLine("Uso: --crea-utente <email> \"<Nome>\" <base|avanzato|pro>");
        Environment.ExitCode = 2;
        return;
    }
    await using var scope = app.Services.CreateAsyncScope();
    var users = scope.ServiceProvider.GetRequiredService<UserManager<Studente>>();
    var adesso = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
    var email = args[i + 1].Trim();
    const string maiuscole = "ABCDEFGHJKLMNPQRSTUVWXYZ", minuscole = "abcdefghijkmnopqrstuvwxyz", cifre = "23456789", simboli = "-_!#";
    var tutti = maiuscole + minuscole + cifre;
    var pw = new List<char> { maiuscole[System.Security.Cryptography.RandomNumberGenerator.GetInt32(maiuscole.Length)], minuscole[System.Security.Cryptography.RandomNumberGenerator.GetInt32(minuscole.Length)], cifre[System.Security.Cryptography.RandomNumberGenerator.GetInt32(cifre.Length)], simboli[System.Security.Cryptography.RandomNumberGenerator.GetInt32(simboli.Length)] };
    while (pw.Count < 16) pw.Add(tutti[System.Security.Cryptography.RandomNumberGenerator.GetInt32(tutti.Length)]);
    var password = new string(pw.OrderBy(_ => System.Security.Cryptography.RandomNumberGenerator.GetInt32(1000)).ToArray());

    var s = await users.FindByEmailAsync(email);
    IdentityResult esito;
    if (s is null)
    {
        s = Studente.Create(email, args[i + 2], pianoNuovo, adesso);
        s.EmailConfirmed = true; s.InvitoAccettatoIl = adesso; s.Interno = true; s.NoteAdmin = "Account di prova";
        esito = await users.CreateAsync(s, password);
    }
    else
    {
        s.Piano = pianoNuovo; s.Stato = GECO.Corso.Domain.Enums.StatoStudente.Attivo; s.EmailConfirmed = true; s.Interno = true;
        var token = await users.GeneratePasswordResetTokenAsync(s);
        esito = await users.ResetPasswordAsync(s, token, password);
        if (esito.Succeeded) esito = await users.UpdateAsync(s);
    }
    if (!esito.Succeeded) { Console.Error.WriteLine("Non riuscito: " + string.Join("; ", esito.Errors.Select(e => e.Description))); Environment.ExitCode = 1; return; }
    Console.WriteLine($"EMAIL={email}");
    Console.WriteLine($"PIANO={pianoNuovo}");
    Console.WriteLine($"PASSWORD={password}");
    return;
}

// Diagnostica: `dotnet GECO.Corso.Web.dll --prova-conversione <file video>` converte il file in una cartella temporanea
// con gli stessi strumenti del pannello e stampa l'esito. Serve a controllare ffmpeg sul server senza passare dal browser.
if (args.Contains("--prova-conversione"))
{
    var file = args[Array.IndexOf(args, "--prova-conversione") + 1];
    var media = app.Services.GetRequiredService<IMediaTools>();
    var tmp = Path.Combine(Path.GetTempPath(), "prova-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(tmp);
    try
    {
        var probe = await media.ProbeAsync(file, CancellationToken.None);
        Console.WriteLine($"Letto: {probe.Width}x{probe.Height}, {probe.Fps:F1} fps, {probe.Duration:F1} s, audio: {(probe.HasAudio ? "sì" : "no")}");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ultimo = -10;
        await media.ConvertiHlsAsync(file, tmp, probe, p => { if (p >= ultimo + 25) { ultimo = p; Console.WriteLine($"  conversione {p}%"); } }, CancellationToken.None);
        Console.WriteLine($"Convertito in {sw.Elapsed.TotalSeconds:F1} s: {string.Join(", ", Directory.GetDirectories(tmp).Select(Path.GetFileName))}; segmenti: {Directory.GetFiles(tmp, "*.ts", SearchOption.AllDirectories).Length}");
        var poster = await media.EstraiPosterAsync(file, probe.Duration, Path.Combine(tmp, "poster.jpg"), CancellationToken.None);
        Console.WriteLine($"Poster: {(poster ? new FileInfo(Path.Combine(tmp, "poster.jpg")).Length / 1024 + " KB" : "non creato")}");
        Console.WriteLine("OK: ffmpeg funziona.");
    }
    finally { try { Directory.Delete(tmp, true); } catch { } }
    return;
}

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseSerilogRequestLogging(o => o.GetLevel = (ctx, _, ex) =>
    ex is not null ? LogEventLevel.Error
    : ctx.Request.Path.StartsWithSegments("/video") || ctx.Request.Path.StartsWithSegments("/api/avanzamento") ? LogEventLevel.Verbose
    : LogEventLevel.Information);
app.UseCorsoSecurityHeaders();
// Il rate limiter sta PRIMA delle pagine di stato: un 429 deve restare un 429, non diventare un redirect.
app.UseRateLimiter();
app.UseWhen(ctx => !SecurityHeaders.IsNonPage(ctx.Request.Path),
    b => b.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.UseCorsoAnalisi();

app.MapStaticAssets().AllowAnonymous(); // CSS, JS e font devono servirsi anche prima del login
app.MapCorsoEndpoints();
app.MapContenutiEndpoints();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

public partial class Program;
