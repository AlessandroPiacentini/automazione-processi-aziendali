using System.Text;
using System.Text.Json;
using GECO.Omni.Abstractions;
using GECO.Omni.Audit.Extensions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Cqs.Server;
using GECO.Omni.Cqs.Server.Correzioni;
using GECO.Omni.Cqs.Server.Decisioni;
using GECO.Omni.Cqs.Server.Definizioni;
using GECO.Omni.Cqs.Server.Errori;
using GECO.Omni.Cqs.Server.Istruttorie;
using GECO.Omni.Cqs.Server.Pratiche;
using GECO.Omni.Cqs.Server.Registro;
using GECO.Omni.Cqs.Server.Salute;
using GECO.Omni.Cqs.Server.Sicurezza;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Definizioni;
using GECO.Omni.Istruttoria.Persistenza;
using GECO.Omni.Memory;
using GECO.Omni.Memory.Documents.Parsers;
using GECO.Omni.Providers.OpenAi;
using GECO.Omni.Providers.OpenRouter.Extensions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var repoRoot = TrovaRadiceRepo(AppContext.BaseDirectory);

// --- Configurazione ---------------------------------------------------
builder.Services.Configure<ServerOptions>(builder.Configuration.GetSection("GECOOmniServer"));
builder.Services.Configure<OpzioniAutenticazione>(builder.Configuration.GetSection("GECOOmniServer:Autenticazione"));

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    o.SerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;
});

// --- Logging (ADR-14: id, mai valori/nominativi) -----------------------
builder.Services.AddLogging(b => b.AddConsole());

// --- Autenticazione (ADR-09) --------------------------------------------
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IAgenticContextProvider, HttpClaimsAgenticContextProvider>();
builder.Services.AddSingleton<EmettitoreToken>();

builder.Services.AddAuthentication("Smart")
    .AddPolicyScheme("Smart", "JWT o X-Api-Key", opzioni =>
    {
        opzioni.ForwardDefaultSelector = ctx =>
            ctx.Request.Headers.ContainsKey(SchemaApiKey.NomeIntestazione) ? SchemaApiKey.Nome : JwtBearerDefaults.AuthenticationScheme;
    })
    .AddScheme<ApiKeyAuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(SchemaApiKey.Nome, _ => { })
    .AddJwtBearer(opzioni =>
    {
        var autenticazione = builder.Configuration.GetSection("GECOOmniServer:Autenticazione").Get<OpzioniAutenticazione>() ?? new OpzioniAutenticazione();
        opzioni.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = autenticazione.Issuer,
            ValidateAudience = true,
            ValidAudience = autenticazione.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = string.IsNullOrWhiteSpace(autenticazione.ChiaveFirmaJwt)
                ? new SymmetricSecurityKey(new byte[32]) // fail-closed: una chiave da 32 zero non firma mai un token valido emesso da EmettitoreToken
                : new SymmetricSecurityKey(Encoding.UTF8.GetBytes(autenticazione.ChiaveFirmaJwt)),
        };
    });
builder.Services.AddAuthorization();

var opzioniServerAvvio = builder.Configuration.GetSection("GECOOmniServer").Get<ServerOptions>() ?? new ServerOptions();

// --- Controlli esterni dichiarati (F3.9, ADR-15) ------------------------
// "La lista fittizia pep-test.json e StubSicLookup sono ammessi SOLO con Ambiente=Demo (avvio
// rifiutato altrimenti)" — controllato PRIMA di ogni altra registrazione, fail-fast (stesso principio
// di RegistroDominioValidator: un errore di configurazione blocca l'avvio, non il primo calcolo).
if (opzioniServerAvvio.Ambiente != AmbienteValori.Demo &&
    (opzioniServerAvvio.Aml.PepFittiziaAttiva || opzioniServerAvvio.Aml.SicFittizioAttivo))
{
    throw new InvalidOperationException(
        $"Configurazione rifiutata (ADR-15): la lista PEP fittizia e/o lo stub SIC sono attivi (GECOOmniServer:Aml) " +
        $"ma l'ambiente dichiarato è '{opzioniServerAvvio.Ambiente}', non '{AmbienteValori.Demo}'. " +
        "Disattivarli, o dichiarare esplicitamente Ambiente=demo.");
}
if (opzioniServerAvvio.Ambiente == AmbienteValori.Demo && opzioniServerAvvio.Aml.PepFittiziaAttiva)
{
    // Stub dimostrativo (Cqs.Core) — mai in Poc/Produzione, il controllo sopra lo garantisce.
    builder.Services.AddSingleton<IAmlScreeningService>(sp => new PepListAmlScreeningService(
        new AmlScreeningOptions { PercorsoLista = Path.Combine(repoRoot, opzioniServerAvvio.Aml.PercorsoListaPep) },
        sp.GetService<ILogger<PepListAmlScreeningService>>()));
    builder.Services.AddSingleton<GECO.Omni.Istruttoria.IAmlScreeningGenerico, AmlScreeningServiceGenericoAdapter>();
}
if (opzioniServerAvvio.Ambiente == AmbienteValori.Demo && opzioniServerAvvio.Aml.SicFittizioAttivo)
{
    // Nessun nodo "sic" nella pipeline generica oggi (OrchestratoreIstruttoria non lo consuma) —
    // registrato comunque per completezza dichiarata (ADR-15 nomina esplicitamente questa porta),
    // pronto per un futuro consumatore, dichiarato non finto.
    builder.Services.AddSingleton<ISicLookup, StubSicLookup>();
}

// --- Persistenza (F3.1) --------------------------------------------------
Action<ArchivioDocumentiOptions> configuraArchivio = o => o.CartellaRadice = Path.Combine(repoRoot, opzioniServerAvvio.ArchivioDocumenti);
_ = opzioniServerAvvio.DbProvider.ToLowerInvariant() switch
{
    "sqlite" => builder.Services.AddIstruttoriaPersistenzaSqlite(opzioniServerAvvio.DbConnectionString, configuraArchivio),
    "postgresql" => builder.Services.AddIstruttoriaPersistenzaPostgreSql(opzioniServerAvvio.DbConnectionString, configuraArchivio),
    _ => throw new NotSupportedException($"DbProvider '{opzioniServerAvvio.DbProvider}' non supportato: usare 'sqlite' o 'postgresql'."),
};

builder.Services.AddScoped<PraticaRepository>();
builder.Services.AddScoped<CorrezioniRepository>();
builder.Services.AddScoped<DecisioniRepository>();

// --- Registro di tracciabilità (F3.5, ADR-06/ADR-07) --------------------
builder.Services.AddAuditLog(o => o.ConnectionString = $"Data Source={Path.Combine(repoRoot, opzioniServerAvvio.AuditDb)}");
builder.Services.AddSingleton<RegistroPraticaTrail>();
builder.Services.AddSingleton(new RepoRootProvider(repoRoot));

// --- Motore di istruttoria -------------------------------------------------
builder.Services.AddSingleton(_ => new FileSystemDefinizioneStore(
    Path.Combine(repoRoot, opzioniServerAvvio.PercorsoDefinizioni), repoRoot,
    Path.Combine(repoRoot, opzioniServerAvvio.PercorsoCatalogo),
    Path.Combine(repoRoot, opzioniServerAvvio.PercorsoPolicy)));

builder.Services.AddSingleton<IDocumentParser>(_ => new CompositeDocumentParser(
[
    new PlainTextDocumentParser(),
    new MarkdownDocumentParser(),
    new HtmlDocumentParser(),
    new PdfDocumentParser(),
    new WordDocumentParser(),
]));
builder.Services.AddSingleton<IRiquadroLocator, GECO.Omni.Istruttoria.Core.Motori.PdfPigRiquadroLocator>();

// Registro dei calcoli di dominio (F2.8/§3.5 architettura) — un solo calcolo oggi (CQS), stesso
// riferimento che cqs.yaml dichiara in calcoli[0].riferimento.
const string riferimentoQuotaCedibile = "GECO.Omni.Cqs.Core.QuotaCedibileCalcoloDominio, GECO.Omni.Cqs.Core";
builder.Services.AddSingleton<IQuotaCedibileCalculator, QuotaCedibileCalculator>();
builder.Services.AddSingleton<IReadOnlyDictionary<string, ICalcoloDominio>>(sp => new Dictionary<string, ICalcoloDominio>
{
    [riferimentoQuotaCedibile] = new QuotaCedibileCalcoloDominio(sp.GetRequiredService<IQuotaCedibileCalculator>()),
});

// Provider LLM reale, sotto la chiave "llm" (stessa convenzione di DemoRuntime, App.IstruttoriaDemoWeb)
// — usato solo da SchemaGuidataEstrattoreFactory (produzione); i test sostituiscono IEstrattoreFactory.
var apiKeyLlm = builder.Configuration["GECOOmniServer:Llm:ApiKey"] ?? "";
switch (opzioniServerAvvio.Llm.Provider)
{
    case ProviderRealiValori.OpenAiDiretto:
        builder.Services.AddOpenAiProvider(o => o.ApiKey = apiKeyLlm, providerKey: SchemaGuidataEstrattoreFactory.ChiaveProviderLlm);
        break;
    case ProviderRealiValori.OpenRouter:
        builder.Services.AddOpenRouterProvider(o =>
        {
            o.ApiKey = apiKeyLlm;
            o.Model = opzioniServerAvvio.Llm.Model;
            o.Seed = opzioniServerAvvio.Llm.Seed;
            o.ProviderOrder = opzioniServerAvvio.Llm.ProviderOrder;
            o.AllowFallbacks = opzioniServerAvvio.Llm.AllowFallbacks;
        }, providerKey: SchemaGuidataEstrattoreFactory.ChiaveProviderLlm);
        break;
    default:
        throw new NotSupportedException($"Provider LLM '{opzioniServerAvvio.Llm.Provider}' non supportato.");
}

builder.Services.AddSingleton<IEstrattoreFactory, SchemaGuidataEstrattoreFactory>();
builder.Services.AddSingleton(_ => new EventiEsecuzioneStore($"Data Source={Path.Combine(repoRoot, opzioniServerAvvio.EventiEsecuzioneDb)}"));
builder.Services.AddSingleton<IstruttoriaQueue>();
builder.Services.AddHostedService<IstruttoriaWorker>();
builder.Services.AddSingleton<IdempotencyStoreInMemoria>();

// --- OpenAPI (ADR-10) --------------------------------------------------
builder.Services.AddOpenApi("v1");

var app = builder.Build();

// --- Migrazione iniziale (F3.1: "il chiamante applica esplicitamente le migrazioni") -----------
using (var scope = app.Services.CreateScope())
{
    var dbFactory = scope.ServiceProvider.GetRequiredService<IIstruttoriaDbContextFactory>();
    await using var db = await dbFactory.CreateDbContextAsync();
    await db.Database.MigrateAsync();

    // Stesso controllo di avvio della demo (RegistroDominioValidator, F2.8): un calcolo dichiarato in
    // una definizione ma non risolvibile blocca l'avvio, non il primo calcolo eseguito.
    var definizioneStore = scope.ServiceProvider.GetRequiredService<FileSystemDefinizioneStore>();
    var calcolatori = scope.ServiceProvider.GetRequiredService<IReadOnlyDictionary<string, ICalcoloDominio>>();
    foreach (var id in await definizioneStore.ElencaIdAsync())
    {
        var definizione = await definizioneStore.OttieniAsync(id);
        if (definizione is not null)
            RegistroDominioValidator.Valida(definizione, calcolatori);
    }
}

// --- Pipeline ------------------------------------------------------------
if (app.Environment.IsDevelopment())
    app.UseDeveloperExceptionPage();

// F3.11, D-08 (docs-prodotto/08-decisioni-e-rischi.md): interfaccia dell'operatore come pagine
// statiche (vanilla JS, nessun framework, stesso stile di App.IstruttoriaDemoWeb/wwwroot) — parla
// SOLO con /api/v1 pubblica, mai un accesso diretto a repository/servizi interni. Nessuna
// autenticazione qui: gli asset statici sono pubblici, i dati che la pagina chiede sono protetti
// dall'API stessa (Bearer JWT), stesso principio del bundle JS di una SPA qualunque.
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseMiddleware<TenantIdCorpoMiddleware>();
app.UseAuthentication();
app.UseAuthorization();

// ADR-10: "documento generato ... servito su /openapi/v1.json" — sempre, non solo in sviluppo (la
// forma del contratto non è un segreto, ed è esattamente ciò che il test di snapshot verifica).
app.MapOpenApi("/openapi/v1.json").AllowAnonymous();

app.MappaAccessoEndpoints();
app.MappaDefinizioniEndpoints();
app.MappaPraticheEndpoints();
app.MappaIstruttorieEndpoints();
app.MappaCorrezioniEndpoints();
app.MappaDecisioniEndpoints();
app.MappaRegistroEndpoints();
app.MappaSaluteEndpoints();

app.Run();

static string TrovaRadiceRepo(string partenza)
{
    var dir = new DirectoryInfo(partenza);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
        dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("Radice del repository non trovata (GECO.Omni.Cqs.slnx non incontrato risalendo da " + partenza + ").");
}

/// <summary>Punto di ingresso esposto per <c>WebApplicationFactory&lt;Program&gt;</c> (test d'integrazione).</summary>
public partial class Program;
