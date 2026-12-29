using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Mailing;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace GECO.Corso.IntegrationTests.Infrastructure;

public class CapturingMailSender : IMailSender
{
    public List<MailMessageData> Sent { get; } = new();
    public bool Configured => true;
    /// <summary>Simula un SMTP che non risponde.</summary>
    public bool Fail { get; set; }
    public Task SendAsync(MailMessageData message, CancellationToken ct = default)
    {
        if (Fail) throw new InvalidOperationException("SMTP non raggiungibile (finto)");
        lock (Sent) Sent.Add(message);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Un'istanza per test class: SQLite in memoria con migration reali, cartelle video/allegati temporanee,
/// orologio finto che parte dall'ora reale (i cookie usano l'orologio di sistema), email catturate.
/// </summary>
public class CorsoWebApplicationFactory : WebApplicationFactory<Program>
{
    public const string Password = "Password-di-prova-1";
    public const string VideoKey = "chiave-di-test-lunga-almeno-32-caratteri-0123456789";

    /// <summary>Limite di login al minuto: alto di default (i test fanno molti accessi); un test dedicato usa il valore reale.</summary>
    public int LimiteLogin { get; init; } = 1000;

    /// <summary>Abilita i pagamenti Stripe con chiavi finte e HTTP finto (nessuna rete).</summary>
    public bool StripeAbilitato { get; init; }
    public const string StripeWebhookSecret = "whsec_test_secret_per_i_test";
    public FakeStripeHandler StripeHttp { get; } = new();
    public FakePaymentLookup Lookup { get; } = new();
    public FakeAbbonamenti Abbonamenti { get; } = new();

    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    public FakeTimeProvider Time { get; } = new(DateTimeOffset.UtcNow);
    public CapturingMailSender Mail { get; } = new();
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "corso-test-" + Guid.NewGuid().ToString("N"));
    public string VideoRoot => Path.Combine(Root, "video");
    public string AllegatiRoot => Path.Combine(Root, "allegati");
    public string LavoroRoot => Path.Combine(Root, "lavoro");
    public FakeMediaTools Media { get; } = new();

    public CorsoWebApplicationFactory()
    {
        _conn.Open();
        Directory.CreateDirectory(VideoRoot);
        Directory.CreateDirectory(AllegatiRoot);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Corso:VideoRoot", VideoRoot);
        builder.UseSetting("Corso:AllegatiRoot", AllegatiRoot);
        builder.UseSetting("Corso:LavoroRoot", LavoroRoot);
        builder.UseSetting("Corso:BaseUrl", "https://corso.test");
        builder.UseSetting("VideoToken:Key", VideoKey);
        if (StripeAbilitato)
        {
            builder.UseSetting("Stripe:Enabled", "true");
            builder.UseSetting("Stripe:SecretKey", "sk_test_finta");
            builder.UseSetting("Stripe:WebhookSecret", StripeWebhookSecret);
        }
        builder.UseSetting("RateLimit:LoginPerMinute", LimiteLogin.ToString());
        builder.UseSetting("Logging:Directory", Path.Combine(Root, "logs"));

        builder.ConfigureServices(s =>
        {
            s.RemoveAll<DbContextOptions<CorsoDbContext>>();
            s.RemoveAll<CorsoDbContext>();
            s.AddDbContext<CorsoDbContext>(o => o.UseSqlite(_conn));

            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(Time);

            s.RemoveAll<GECO.Corso.Web.Billing.IStripeClientFactory>();
            s.AddSingleton<GECO.Corso.Web.Billing.IStripeClientFactory>(new FakeStripeClientFactory(StripeHttp));
            s.RemoveAll<GECO.Corso.Web.Billing.IStripePaymentLookup>();
            s.AddSingleton<GECO.Corso.Web.Billing.IStripePaymentLookup>(Lookup);
            s.RemoveAll<GECO.Corso.Web.Billing.IStripeAbbonamenti>();
            s.AddSingleton<GECO.Corso.Web.Billing.IStripeAbbonamenti>(Abbonamenti);

            // conversione video: strumenti finti e nessun lavoratore in background (i test lo chiamano a mano)
            s.RemoveAll<GECO.Corso.Infrastructure.Content.IMediaTools>();
            s.AddSingleton<GECO.Corso.Infrastructure.Content.IMediaTools>(Media);
            foreach (var d in s.Where(x => x.ImplementationType == typeof(GECO.Corso.Infrastructure.Content.ConversioneWorker)).ToList()) s.Remove(d);

            s.RemoveAll<IMailSender>();
            s.AddSingleton<IMailSender>(Mail);
        });
    }

    public HttpClient NewClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        HandleCookies = true,
        BaseAddress = new Uri("https://localhost"),
    });

    public async Task<T> WithDbAsync<T>(Func<CorsoDbContext, IServiceProvider, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<CorsoDbContext>(), scope.ServiceProvider);
    }

    public Task WithDbAsync(Func<CorsoDbContext, IServiceProvider, Task> action)
        => WithDbAsync<int>(async (db, sp) => { await action(db, sp); return 0; });

    public async Task<Studente> CreaStudenteAsync(string email, Piano piano, StatoStudente stato = StatoStudente.Attivo, bool admin = false)
    {
        return await WithDbAsync(async (db, sp) =>
        {
            var users = sp.GetRequiredService<UserManager<Studente>>();
            var s = Studente.Create(email, email.Split('@')[0], piano, Time.GetUtcNow().UtcDateTime);
            s.EmailConfirmed = true;
            s.InvitoAccettatoIl = s.CreatoIl;
            s.Stato = stato;
            var r = await users.CreateAsync(s, Password);
            if (!r.Succeeded) throw new InvalidOperationException(string.Join(";", r.Errors.Select(e => e.Description)));
            if (admin)
            {
                var roles = sp.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
                if (!await roles.RoleExistsAsync("Admin")) await roles.CreateAsync(new IdentityRole<Guid>("Admin") { Id = Guid.NewGuid() });
                await users.AddToRoleAsync(s, "Admin");
            }
            return s;
        });
    }

    /// <summary>Pubblica una lezione del catalogo e crea file video e allegato finti.</summary>
    public async Task<Guid> PreparaLezioneAsync(string numero, bool pubblicata, Piano? pianoMinimo = null, bool conVideo = true)
    {
        var id = await WithDbAsync(async (db, _) =>
        {
            var l = await db.Lezioni.SingleAsync(x => x.Numero == numero);
            l.Pubblicata = pubblicata;
            if (pianoMinimo is not null) l.PianoMinimo = pianoMinimo.Value;
            l.DurataSecondi = 600;
            if (conVideo) { l.CartellaHls = numero; l.FileSottotitoli = "sottotitoli.vtt"; }
            var all = Allegato.Create(l.Id, "Appunti", $"{numero} - Appunti.pdf", $"{numero}/appunti.pdf", 10, 1);
            db.Allegati.Add(all);
            await db.SaveChangesAsync();
            return l.Id;
        });

        Directory.CreateDirectory(Path.Combine(AllegatiRoot, numero));
        await File.WriteAllTextAsync(Path.Combine(AllegatiRoot, numero, "appunti.pdf"), "%PDF-finto");

        Directory.CreateDirectory(Path.Combine(VideoRoot, "_poster"));
        await File.WriteAllBytesAsync(Path.Combine(VideoRoot, "_poster", numero + ".jpg"), [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4]);

        if (conVideo)
        {
            var dir = Path.Combine(VideoRoot, numero);
            Directory.CreateDirectory(Path.Combine(dir, "720p"));
            await File.WriteAllTextAsync(Path.Combine(dir, "master.m3u8"), "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=2500000,RESOLUTION=1280x720\n720p/index.m3u8\n");
            await File.WriteAllTextAsync(Path.Combine(dir, "720p", "index.m3u8"), "#EXTM3U\n#EXT-X-TARGETDURATION:6\n#EXTINF:6.0,\nseg_0000.ts\n#EXT-X-ENDLIST\n");
            await File.WriteAllBytesAsync(Path.Combine(dir, "720p", "seg_0000.ts"), new byte[64 * 1024]);
            await File.WriteAllTextAsync(Path.Combine(dir, "sottotitoli.vtt"), "WEBVTT\n\n00:00:01.000 --> 00:00:02.000\nCiao\n");
            await File.WriteAllTextAsync(Path.Combine(dir, "manifest.json"), "{\"numero\":\"" + numero + "\"}");
        }
        return id;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _conn.Dispose();
        try { Directory.Delete(Root, true); } catch { /* file ancora aperti da Serilog: non importa */ }
    }
}


/// <summary>Finto Stripe per gli abbonamenti: registra le chiamate e può simulare un errore.</summary>
public class FakeAbbonamenti : GECO.Corso.Web.Billing.IStripeAbbonamenti
{
    public List<(string Sub, int Rate)> Programmati { get; } = new();
    public List<string> Annullati { get; } = new();
    public bool FallisciProgrammazione { get; set; }

    public Task ProgrammaFineAsync(string subscriptionId, int rate, CancellationToken ct = default)
    {
        if (FallisciProgrammazione) throw new InvalidOperationException("Stripe non risponde (prova)");
        lock (Programmati) Programmati.Add((subscriptionId, rate));
        return Task.CompletedTask;
    }

    public Task AnnullaAsync(string subscriptionId, CancellationToken ct = default)
    {
        lock (Annullati) Annullati.Add(subscriptionId);
        return Task.CompletedTask;
    }
}

public class FakePaymentLookup : GECO.Corso.Web.Billing.IStripePaymentLookup
{
    public string? Metodo { get; set; } = "card";
    public Task<string?> GetPaymentMethodTypeAsync(string paymentIntentId, CancellationToken ct = default) => Task.FromResult(Metodo);
}

/// <summary>HTTP finto per Stripe: registra le richieste e risponde con una Checkout Session di prova.</summary>
public class FakeStripeHandler : HttpMessageHandler
{
    public List<(string Path, Dictionary<string, string> Form)> Richieste { get; } = new();
    /// <summary>Lookup key per cui il finto Stripe restituisce un prezzo.</summary>
    public HashSet<string> PrezziNoti { get; } = new() { "corso_base", "corso_avanzato", "corso_pro" };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var corpo = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        var form = new Dictionary<string, string>();
        foreach (var coppia in corpo.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = coppia.IndexOf('=');
            if (i < 0) continue;
            form[Uri.UnescapeDataString(coppia[..i].Replace('+', ' '))] = Uri.UnescapeDataString(coppia[(i + 1)..].Replace('+', ' '));
        }
        lock (Richieste) Richieste.Add((request.RequestUri!.AbsolutePath, form));

        if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/v1/prices")
        {
            // lookup_keys[0]=corso_base  ->  un prezzo di prova per quella chiave (o nessuno se la chiave non è "nota")
            var query = Uri.UnescapeDataString(request.RequestUri.Query);
            var chiave = query.Split('&').Select(q => q.TrimStart('?')).FirstOrDefault(q => q.StartsWith("lookup_keys"))?.Split('=')[1] ?? "";
            var presente = PrezziNoti.Contains(chiave);
            var importo = chiave switch { "corso_base" => 99900, "corso_avanzato" => 149900, _ => 199900 };
            var dati = presente ? "{\"id\":\"price_lk_" + chiave + "\",\"object\":\"price\",\"lookup_key\":\"" + chiave + "\",\"active\":true,\"unit_amount\":" + importo + ",\"currency\":\"eur\"}" : "";
            var lista = "{\"object\":\"list\",\"has_more\":false,\"url\":\"/v1/prices\",\"data\":[" + dati + "]}";
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(lista, System.Text.Encoding.UTF8, "application/json") };
        }

        if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/v1/coupons")
        {
            var coupon = "{\"id\":\"coupon_test_finto\",\"object\":\"coupon\",\"amount_off\":" + (form.TryGetValue("amount_off", out var ao) ? ao : "0") + "}";
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(coupon, System.Text.Encoding.UTF8, "application/json") };
        }

        var json = "{\"id\":\"cs_test_finta\",\"object\":\"checkout.session\",\"url\":\"https://checkout.stripe.com/c/pay/cs_test_finta\"}";
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
    }
}

public class FakeStripeClientFactory(FakeStripeHandler handler) : GECO.Corso.Web.Billing.IStripeClientFactory
{
    public Stripe.StripeClient Create(string apiKey)
        => new(apiKey, httpClient: new Stripe.SystemNetHttpClient(new HttpClient(handler)));
}


/// <summary>ffmpeg finto: scrive una playlist e un segmento al posto del video vero.</summary>
public class FakeMediaTools : GECO.Corso.Infrastructure.Content.IMediaTools
{
    public bool FallisciConversione { get; set; }
    public double DurataSecondi { get; set; } = 120;

    public Task<GECO.Corso.Import.ProbeInfo> ProbeAsync(string sorgente, CancellationToken ct)
    {
        // il "video" di prova è valido solo se contiene la parola VIDEO
        if (!File.ReadAllText(sorgente).Contains("VIDEO")) throw new InvalidOperationException("Il file non sembra un video valido.");
        return Task.FromResult(new GECO.Corso.Import.ProbeInfo(DurataSecondi, 1920, 1080, 30, true));
    }

    public Task ConvertiHlsAsync(string sorgente, string destinazione, GECO.Corso.Import.ProbeInfo probe, Action<int> progresso, CancellationToken ct)
    {
        progresso(30);
        if (FallisciConversione) throw new InvalidOperationException("ffmpeg non è riuscito a convertire il video: errore finto");
        Directory.CreateDirectory(Path.Combine(destinazione, "720p"));
        File.WriteAllText(Path.Combine(destinazione, "master.m3u8"), "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=2500000,RESOLUTION=1280x720\n720p/index.m3u8\n");
        File.WriteAllText(Path.Combine(destinazione, "720p", "index.m3u8"), "#EXTM3U\n#EXT-X-TARGETDURATION:6\n#EXTINF:6.0,\nseg_0000.ts\n#EXT-X-ENDLIST\n");
        File.WriteAllBytes(Path.Combine(destinazione, "720p", "seg_0000.ts"), new byte[2048]);
        progresso(100);
        return Task.CompletedTask;
    }

    public Task<bool> EstraiPosterAsync(string sorgente, double durataSecondi, string jpgPath, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(jpgPath)!);
        File.WriteAllBytes(jpgPath, [0xFF, 0xD8, 0xFF, 0xE0, 9, 9]);
        return Task.FromResult(true);
    }
}
