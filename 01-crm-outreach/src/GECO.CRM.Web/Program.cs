using System.Text.Json.Serialization;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using GECO.CRM.Infrastructure.Seeding;
using GECO.CRM.Infrastructure.Verification;
using GECO.CRM.Web.Components;
using GECO.CRM.Web.Endpoints;
using GECO.CRM.Web.Mcp;
using GECO.CRM.Web.Components.Ui;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();

builder.Services.AddCrmPersistence(builder.Configuration.GetConnectionString("CrmDb")!);
builder.Services.AddCrmRepositories();
builder.Services.AddEmailVerification(builder.Configuration);
builder.Services.AddScoped<DataImporter>();
builder.Services.AddScoped<ToastService>();
builder.Services.AddScoped<VerticalContext>();
builder.Services.AddScoped<ActivityBackfillService>();
builder.Services.AddScoped<ContactDeduplicationService>();
builder.Services.AddScoped<OutreachMigrationService>();
builder.Services.AddScoped<VerticalSeedService>();
builder.Services.AddScoped<AziendaBackfillService>();
builder.Services.AddScoped<ForbiddenPhraseSeedService>();
builder.Services.AddScoped<SequenceSeedService>();
builder.Services.AddScoped<TemplateVersionBackfillService>();

builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();

// ── Forwarded headers (nginx termina il TLS davanti a Kestrel) ──────────────────
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// ── Auth: OIDC → GECO.Auth (auth.example.com) ───────────────────────────────────
// Nessun utente/password locale: unico schema di login è OIDC, la Cookie è solo il
// contenitore della sessione dopo il round-trip.
builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
})
.AddCookie(options =>
{
    options.Cookie.Name = ".GECO.CRM";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
})
.AddOpenIdConnect(options =>
{
    var gecoAuth = builder.Configuration.GetSection("GecoAuth");
    options.Authority = gecoAuth["Authority"];
    options.ClientId = gecoAuth["ClientId"];
    options.ClientSecret = gecoAuth["ClientSecret"];

    options.ResponseType = OpenIdConnectResponseType.Code;
    options.UsePkce = true;

    // offline_access/geco.app.access: stesso set richiesto dagli altri consumer GECO.Auth
    // — geco.app.access è la claim che GECO.Auth usa per
    // verificare che l'utente abbia un UserAppAccess abilitato per "geco-crm" prima di rilasciare
    // il token; senza questo scope il consenso dell'app non viene registrato correttamente.
    options.Scope.Clear();
    options.Scope.Add("openid");
    options.Scope.Add("profile");
    options.Scope.Add("email");
    options.Scope.Add("offline_access");
    options.Scope.Add("geco.app.access");

    // Il cookie di sessione porta solo i claim, mai i JWT grezzi: altrimenti supera
    // facilmente la dimensione massima header di Kestrel/nginx.
    options.SaveTokens = false;
    options.GetClaimsFromUserInfoEndpoint = true;
})
.AddScheme<AuthenticationSchemeOptions, McpBearerAuthHandler>(McpBearerAuthHandler.SchemeName, _ => { });

// ── OAuth reale per /mcp (Claude/Cowork) ──────────────────────────────────────────
// Claude tenta di default un round-trip OAuth (Dynamic Client Registration) verso qualunque
// connettore MCP remoto: senza questo, il tentativo fallisce subito ("Couldn't register with ...
// sign-in service") perché /mcp non è di per sé un authorization server. Qui si registra la
// validazione dei token OAuth reali emessi da GECO.Auth per il client dedicato "claude-cowork" — via
// introspezione (RFC 7662), perché i token di GECO.Auth sono cifrati (AddEncryptionKey lato server),
// non JWT validabili localmente. Il token statico CRM_MCP_TOKEN (McpBearerAuthHandler) resta valido
// in parallelo per altri usi automatizzati — le due scheme sono entrambe accettate su /mcp (vedi
// app.MapMcp sotto), non una sostituisce l'altra.
builder.Services.AddOpenIddict()
    .AddValidation(options =>
    {
        options.SetIssuer($"{builder.Configuration["GecoAuth:Authority"] ?? "https://auth.example.com"}/");
        // Riusa le credenziali del client "geco-crm" già registrato per il login del portale — non
        // serve un client OAuth separato solo per chiamare /connect/introspect. SetClientSecret lancia
        // se null/vuoto (a differenza di AddOpenIdConnect sopra, tollerante): in locale/test
        // GecoAuth:ClientSecret non è mai configurato (solo env, mai committato), quindi
        // qui serve un fallback esplicito perché l'app parta comunque; in produzione l'env var reale
        // sovrascrive sempre questo default.
        options.UseIntrospection()
            .SetClientId(builder.Configuration["GecoAuth:ClientId"] ?? "geco-crm")
            .SetClientSecret(builder.Configuration["GecoAuth:ClientSecret"] ?? "not-configured-locally");
        options.UseSystemNetHttp();
        options.UseAspNetCore();
    });

builder.Services.AddAuthorization(options =>
{
    // Solo utenti GECO: nessuna pagina o endpoint /api è raggiungibile senza login.
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

// ── MCP: strumenti per Claude/Cowork, riusano gli stessi servizi del portale ──────
builder.Services.AddMcpServer().WithHttpTransport().WithToolsFromAssembly();

// ── Data Protection (chiavi del cookie di sessione — persistenti tra restart) ──
var dpKeyPath = Environment.GetEnvironmentVariable("DATA_PROTECTION_KEY_PATH")
    ?? Path.Combine(builder.Environment.ContentRootPath, "data-protection-keys");
builder.Services.AddDataProtection()
    .SetApplicationName("GECO.CRM")
    .PersistKeysToFileSystem(new DirectoryInfo(dpKeyPath));

var app = builder.Build();

if (builder.Configuration.GetValue("Database:AutoMigrate", true))
{
    await app.Services.MigrateCrmDatabaseAsync();
}

if (args.Contains("--import"))
{
    await RunImportAsync(app.Services, args);
    return;
}

if (args.Contains("--backfill-activities"))
{
    await RunActivityBackfillAsync(app.Services);
    return;
}

if (args.Contains("--dedupe-contacts"))
{
    await RunDeduplicationAsync(app.Services);
    return;
}

if (args.Contains("--seed-verticals"))
{
    await RunVerticalSeedAsync(app.Services);
    return;
}

if (args.Contains("--backfill-aziende"))
{
    await RunAziendaBackfillAsync(app.Services);
    return;
}

if (args.Contains("--seed-forbidden-phrases"))
{
    await RunForbiddenPhraseSeedAsync(app.Services);
    return;
}

if (args.Contains("--seed-sequences"))
{
    await RunSequenceSeedAsync(app.Services);
    return;
}

if (args.Contains("--backfill-template-versions"))
{
    await RunTemplateVersionBackfillAsync(app.Services);
    return;
}

// Configure the HTTP request pipeline.
app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
// Le pagine di errore Blazor (route "/not-found", solo GET/HEAD/POST con antiforgery, e soggetta
// alla FallbackPolicy OIDC come ogni pagina Razor) non vanno applicate alle risposte JSON sotto /api
// né agli endpoint con la propria policy di auth come /unsubscribe, /.well-known/* o /mcp —
// altrimenti un 401/404 a corpo vuoto viene ri-eseguito contro quella pagina: sotto /api un verbo non
// supportato lo maschera da 405/400 (es. PATCH → 404 corretto diventa 405 "GET, HEAD, POST"); su un
// endpoint AllowAnonymous o con scheme dedicato, il 401/404 diventa invece un redirect 302 al
// challenge OIDC di default — bug reale trovato su /mcp: il 401 con WWW-Authenticate emesso da
// McpBearerAuthHandler (necessario per la scoperta OAuth di Claude/Cowork) veniva così mascherato da
// un redirect, che i client OAuth-aware non riconoscono come richiesta di autenticazione valida.
app.UseWhen(
    context => !context.Request.Path.StartsWithSegments("/api")
        && !context.Request.Path.StartsWithSegments("/unsubscribe")
        && !context.Request.Path.StartsWithSegments("/.well-known")
        && !context.Request.Path.StartsWithSegments("/mcp"),
    branch => branch.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));
app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

if (app.Environment.IsDevelopment())
{
    // Tooling di sviluppo, non dati di dominio: esplicitamente fuori dalla FallbackPolicy
    // (altrimenti servirebbe un login solo per leggere lo schema OpenAPI in locale).
    app.MapOpenApi().AllowAnonymous();
    app.MapScalarApiReference().AllowAnonymous();
}

app.MapPost("/Account/Logout", (HttpContext context) =>
    Results.SignOut(
        new Microsoft.AspNetCore.Authentication.AuthenticationProperties { RedirectUri = "/" },
        [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme])
).DisableAntiforgery();

app.MapContactEndpoints();
app.MapTemplateEndpoints();
app.MapSendJobEndpoints();
app.MapStatsEndpoints();
app.MapAnalyticsEndpoints();
app.MapReminderEndpoints();
app.MapVerticalEndpoints();
app.MapAziendaEndpoints();
app.MapUnsubscribeEndpoints();
app.MapOAuthMetadataEndpoints(builder.Configuration);

// Un solo scheme elencato qui (non anche OpenIddictValidation): McpBearerAuthHandler delega
// internamente allo scheme OAuth solo quando il token statico non combacia — elencare entrambi gli
// scheme sulla policy farebbe invocare ASP.NET Core l'uno indipendentemente dall'altro, e un
// fallimento della validazione OAuth (es. GECO.Auth irraggiungibile) diventerebbe un 500 anche per le
// richieste che usano correttamente il token statico. Non lo schema Cookie/OIDC del portale — override
// esplicito della FallbackPolicy per questo solo endpoint.
app.MapMcp("/mcp").RequireAuthorization(policy =>
    policy.AddAuthenticationSchemes(McpBearerAuthHandler.SchemeName)
        .RequireAuthenticatedUser());

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

static async Task RunImportAsync(IServiceProvider services, string[] args)
{
    var seedDir = GetArgValue(args, "--seed-dir") ?? Path.Combine(Directory.GetCurrentDirectory(), "seed");

    using var scope = services.CreateScope();
    var importer = scope.ServiceProvider.GetRequiredService<DataImporter>();
    var result = await importer.ImportAsync(seedDir);

    Console.WriteLine($"Import da '{seedDir}' completato.");
    Console.WriteLine($"Contatti: {result.ContactsCreated} creati, {result.ContactsUpdated} aggiornati, {result.ContactsSkipped} saltati.");
    Console.WriteLine($"Attivita: {result.ActivitiesInserted} inserite, {result.ActivitiesSkippedDuplicate} duplicate (saltate).");
    Console.WriteLine($"Sent-log: {result.SentLogRowsProcessed} righe 'Sent' processate, {result.SentLogRowsSkippedNoMatch} senza contatto corrispondente, {result.SentLogRowsSkippedNotSent} non 'Sent' ignorate.");

    if (result.Warnings.Count > 0)
    {
        Console.WriteLine($"Warning ({result.Warnings.Count}):");
        foreach (var warning in result.Warnings)
        {
            Console.WriteLine($"  - {warning}");
        }
    }
}

static async Task RunActivityBackfillAsync(IServiceProvider services)
{
    using var scope = services.CreateScope();
    var backfillService = scope.ServiceProvider.GetRequiredService<ActivityBackfillService>();
    var result = await backfillService.RunAsync();

    Console.WriteLine($"Backfill activity completato: {result.TemplateKeysBackfilled} TemplateKey, {result.OutcomesBackfilled} Outcome assegnati.");
    foreach (var line in result.Assignments)
    {
        Console.WriteLine($"  - {line}");
    }
}

static async Task RunDeduplicationAsync(IServiceProvider services)
{
    using var scope = services.CreateScope();
    var dedupService = scope.ServiceProvider.GetRequiredService<ContactDeduplicationService>();
    var result = await dedupService.RunAsync();

    Console.WriteLine($"Deduplica completata: {result.GroupsMerged} gruppi di duplicati, {result.ContactsRemoved} contatti rimossi.");
    foreach (var line in result.MergeLog)
    {
        Console.WriteLine($"  - {line}");
    }
}

static async Task RunVerticalSeedAsync(IServiceProvider services)
{
    using var scope = services.CreateScope();
    var seedService = scope.ServiceProvider.GetRequiredService<VerticalSeedService>();
    var result = await seedService.SeedCqsAsync();

    Console.WriteLine(result.Created
        ? $"Seed verticali: creato 'cqs' ({result.VerticalId}) con Playbook v1."
        : $"Seed verticali: 'cqs' esiste già ({result.VerticalId}), nessuna modifica.");
}

static async Task RunAziendaBackfillAsync(IServiceProvider services)
{
    using var scope = services.CreateScope();
    var backfillService = scope.ServiceProvider.GetRequiredService<AziendaBackfillService>();
    var result = await backfillService.RunAsync();

    Console.WriteLine($"Backfill aziende completato: {result.ContactsAssignedToVertical} contatti assegnati al verticale, {result.AziendeCreated} aziende create, {result.ContactsLinkedToAzienda} contatti collegati.");
    foreach (var line in result.Log)
    {
        Console.WriteLine($"  - {line}");
    }
}

static async Task RunForbiddenPhraseSeedAsync(IServiceProvider services)
{
    using var scope = services.CreateScope();
    var seedService = scope.ServiceProvider.GetRequiredService<ForbiddenPhraseSeedService>();
    var result = await seedService.SeedKnownPhraseAsync();

    Console.WriteLine(result.Created
        ? $"Seed blacklist: creata la voce nota ({result.PhraseId})."
        : $"Seed blacklist: la voce nota esiste già ({result.PhraseId}), nessuna modifica.");
}

static async Task RunSequenceSeedAsync(IServiceProvider services)
{
    using var scope = services.CreateScope();
    var seedService = scope.ServiceProvider.GetRequiredService<SequenceSeedService>();
    var result = await seedService.SeedCqsStandardAsync();

    Console.WriteLine(result.Created
        ? $"Seed sequenze: creata 'cqs-standard' ({result.SequenceId})."
        : $"Seed sequenze: 'cqs-standard' esiste già ({result.SequenceId}), nessuna modifica.");
}

static async Task RunTemplateVersionBackfillAsync(IServiceProvider services)
{
    using var scope = services.CreateScope();
    var backfillService = scope.ServiceProvider.GetRequiredService<TemplateVersionBackfillService>();
    var result = await backfillService.RunAsync();

    Console.WriteLine($"Backfill versioni template completato: {result.VersionsCreated} versioni champion create.");
    foreach (var line in result.Log)
    {
        Console.WriteLine($"  - {line}");
    }
}

static string? GetArgValue(string[] args, string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

/// <summary>Espone il Program generato dai top-level statements a WebApplicationFactory&lt;Program&gt; nei test.</summary>
public partial class Program;
