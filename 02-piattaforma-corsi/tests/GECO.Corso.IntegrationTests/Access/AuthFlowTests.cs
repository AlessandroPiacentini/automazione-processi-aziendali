using System.Net;
using System.Text.RegularExpressions;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Services;
using GECO.Corso.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests.Access;

public class AuthFlowTests
{
    private static async Task<bool> EntratoAsync(HttpClient c) => (await c.GetAsync("/")).StatusCode == HttpStatusCode.OK;

    [Fact]
    public async Task Login_corretto_entra_e_scrive_evento()
    {
        using var f = new CorsoWebApplicationFactory();
        var s = await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var c = f.NewClient();
        var r = await HttpHelpers.LoginAsync(c, "a@test.it", CorsoWebApplicationFactory.Password);
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.True(await EntratoAsync(c));
        Assert.True(await f.WithDbAsync((db, _) => db.Eventi.AnyAsync(e => e.StudenteId == s.Id && e.Tipo == TipoEvento.Login)));
    }

    [Fact]
    public async Task Anonimo_viene_mandato_al_login_dalle_pagine_ma_non_dagli_endpoint()
    {
        using var f = new CorsoWebApplicationFactory();
        var c = f.NewClient();
        var home = await c.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, home.StatusCode);
        Assert.Contains("/accedi", home.Headers.Location!.ToString());

        // Mai un redirect su video, allegati, API, health: 401 (o 200 per /health).
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/video/x/master.m3u8")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync($"/allegati/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task Password_sbagliata_non_entra_e_non_rivela_se_l_email_esiste()
    {
        using var f = new CorsoWebApplicationFactory();
        await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var c1 = f.NewClient();
        var r1 = await HttpHelpers.LoginAsync(c1, "a@test.it", "sbagliata-sbagliata");
        var c2 = f.NewClient();
        var r2 = await HttpHelpers.LoginAsync(c2, "nessuno@test.it", "sbagliata-sbagliata");
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        var m = (string h) => Regex.Match(h, "Email o password non corretti").Success;
        Assert.True(m(await r1.Content.ReadAsStringAsync()));
        Assert.True(m(await r2.Content.ReadAsStringAsync()));
        Assert.False(await EntratoAsync(c1));
    }

    [Fact]
    public async Task Dopo_5_tentativi_sbagliati_l_account_si_blocca_anche_con_la_password_giusta()
    {
        using var f = new CorsoWebApplicationFactory();
        await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var c = f.NewClient();
        for (var i = 0; i < 5; i++)
            await HttpHelpers.LoginAsync(c, "a@test.it", "sbagliata-sbagliata");

        var giusta = await HttpHelpers.LoginAsync(c, "a@test.it", CorsoWebApplicationFactory.Password);
        Assert.Equal(HttpStatusCode.OK, giusta.StatusCode); // niente redirect: ancora sulla pagina di accesso
        Assert.False(await EntratoAsync(c));
        // (Il termine dei 15 minuti usa l'orologio di Identity, non TimeProvider: non si può simulare qui.)
    }

    [Fact]
    public async Task Studente_sospeso_non_puo_accedere()
    {
        using var f = new CorsoWebApplicationFactory();
        await f.CreaStudenteAsync("s@test.it", Piano.Pro, StatoStudente.Sospeso);
        var c = f.NewClient();
        var r = await HttpHelpers.LoginAsync(c, "s@test.it", CorsoWebApplicationFactory.Password);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("Email o password non corretti", await r.Content.ReadAsStringAsync());
        Assert.False(await EntratoAsync(c));
    }

    [Fact]
    public async Task La_sessione_cade_entro_un_minuto_dalla_sospensione()
    {
        using var f = new CorsoWebApplicationFactory();
        var s = await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var c = await HttpHelpers.ClientLoggatoAsync(f, "a@test.it");
        Assert.True(await EntratoAsync(c));

        await f.WithDbAsync(async (db, sp) =>
        {
            var users = sp.GetRequiredService<UserManager<Studente>>();
            var u = await users.FindByIdAsync(s.Id.ToString());
            u!.Stato = StatoStudente.Sospeso;
            await users.UpdateAsync(u);
            await users.UpdateSecurityStampAsync(u); // come fa il pannello admin
        });

        f.Time.Advance(TimeSpan.FromMinutes(2));
        var r = await c.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
    }

    [Fact]
    public async Task L_undicesimo_login_in_un_minuto_riceve_429()
    {
        using var f = new CorsoWebApplicationFactory { LimiteLogin = 10 };
        await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var stati = new List<HttpStatusCode>();
        for (var i = 0; i < 11; i++)
            stati.Add((await HttpHelpers.LoginAsync(f.NewClient(), "a@test.it", "sbagliata-sbagliata")).StatusCode);
        Assert.All(stati.Take(10), s => Assert.NotEqual(HttpStatusCode.TooManyRequests, s));
        Assert.Equal(HttpStatusCode.TooManyRequests, stati[10]);
    }

    [Fact]
    public async Task Logout_chiude_la_sessione()
    {
        using var f = new CorsoWebApplicationFactory();
        await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var c = await HttpHelpers.ClientLoggatoAsync(f, "a@test.it");
        var csrf = await HttpHelpers.CsrfAsync(c);
        var r = await c.SendAsync(HttpHelpers.Json(HttpMethod.Post, "/esci", null, csrf));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.False(await EntratoAsync(c));
    }

    [Fact]
    public async Task Login_ignora_returnUrl_non_locali()
    {
        using var f = new CorsoWebApplicationFactory();
        await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var c = f.NewClient();
        var r = await HttpHelpers.PostFormAsync(c, "/accedi?ReturnUrl=https%3A%2F%2Fevil.example%2F",
            new Dictionary<string, string> { ["Input.Email"] = "a@test.it", ["Input.Password"] = CorsoWebApplicationFactory.Password });
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("https://localhost/", r.Headers.Location!.ToString());
    }

    // ---- inviti ----

    private static string Percorso(string link) => new Uri(link).PathAndQuery;

    [Fact]
    public async Task Invito_completo_email_password_login_benvenuto()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        var risultato = await f.WithDbAsync(async (_, sp) =>
            (await sp.GetRequiredService<InviteService>().CreateStudentAsync("nuovo@test.it", "Nuovo Studente", Piano.Avanzato)).Risultato);

        Assert.NotNull(risultato);
        var invito = Assert.Single(f.Mail.Sent);
        Assert.Contains("https://corso.test/invito?u=", invito.Html);
        Assert.Contains("https://corso.test/invito?u=", invito.Text); // il link è anche in chiaro

        var path = Percorso(risultato!.Link);
        var c = f.NewClient();
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(path)).StatusCode);

        // password troppo corta: resta sulla pagina
        var corta = await HttpHelpers.PostFormAsync(c, path, new Dictionary<string, string> { ["Input.Password"] = "corta", ["Input.Conferma"] = "corta" });
        Assert.Equal(HttpStatusCode.OK, corta.StatusCode);

        var ok = await HttpHelpers.PostFormAsync(c, path, new Dictionary<string, string>
            { ["Input.Password"] = "una-password-lunga", ["Input.Conferma"] = "una-password-lunga" });
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.True(await EntratoAsync(c));
        Assert.Equal(2, f.Mail.Sent.Count); // invito + benvenuto
        Assert.Contains("Benvenuto", f.Mail.Sent[1].Subject);

        // il link è monouso
        var riuso = await f.NewClient().GetAsync(path);
        Assert.Contains("non è valido o è scaduto", await riuso.Content.ReadAsStringAsync());

        // e la password scelta funziona al login
        var nuovo = f.NewClient();
        var login = await HttpHelpers.LoginAsync(nuovo, "nuovo@test.it", "una-password-lunga");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
    }

    [Fact]
    public async Task Il_reinvio_invalida_il_link_precedente()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        var (primo, id) = await f.WithDbAsync(async (_, sp) =>
        {
            var r = (await sp.GetRequiredService<InviteService>().CreateStudentAsync("n@test.it", "N", Piano.Base)).Risultato!;
            return (r, r.Studente.Id);
        });
        var secondo = (await f.WithDbAsync((_, sp) => sp.GetRequiredService<InviteService>().ResendAsync(id)))!;

        var vecchio = await f.NewClient().GetAsync(Percorso(primo.Link));
        Assert.Contains("non è valido o è scaduto", await vecchio.Content.ReadAsStringAsync());
        var nuovo = await f.NewClient().GetAsync(Percorso(secondo.Link));
        Assert.DoesNotContain("non è valido o è scaduto", await nuovo.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Link_invito_manomesso_non_vale()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        var r = (await f.WithDbAsync((_, sp) => sp.GetRequiredService<InviteService>().CreateStudentAsync("n@test.it", "N", Piano.Base))).Risultato!;
        var guasto = Percorso(r.Link)[..^3] + "xyz";
        var resp = await f.NewClient().GetAsync(guasto);
        Assert.Contains("non è valido o è scaduto", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Il_link_dell_invito_usa_la_base_configurata_non_l_host_della_richiesta()
    {
        using var f = new CorsoWebApplicationFactory();
        var c = f.NewClient();
        c.DefaultRequestHeaders.Host = "evil.example";
        var r = (await f.WithDbAsync((_, sp) => sp.GetRequiredService<InviteService>().CreateStudentAsync("n@test.it", "N", Piano.Base))).Risultato!;
        Assert.StartsWith("https://corso.test/", r.Link);
        Assert.DoesNotContain("evil.example", f.Mail.Sent[0].Html);
    }

    // ---- reset password ----

    [Fact]
    public async Task Reset_password_stessa_risposta_per_email_nota_e_ignota_e_poi_funziona()
    {
        using var f = new CorsoWebApplicationFactory();
        await f.CreaStudenteAsync("a@test.it", Piano.Base);

        var c1 = f.NewClient();
        var r1 = await HttpHelpers.PostFormAsync(c1, "/password-dimenticata", new Dictionary<string, string> { ["Input.Email"] = "a@test.it" });
        var c2 = f.NewClient();
        var r2 = await HttpHelpers.PostFormAsync(c2, "/password-dimenticata", new Dictionary<string, string> { ["Input.Email"] = "nessuno@test.it" });
        Assert.Equal(r1.StatusCode, r2.StatusCode);
        var t1 = await r1.Content.ReadAsStringAsync();
        var t2 = await r2.Content.ReadAsStringAsync();
        Assert.Contains("Se l'email è registrata", t1);
        Assert.Contains("Se l'email è registrata", t2);
        Assert.Single(f.Mail.Sent); // solo per l'email nota

        var mail = f.Mail.Sent[0];
        var link = Regex.Match(mail.Text, @"https://corso\.test/reimposta-password\?[^\s]+").Value;
        Assert.NotEmpty(link);

        var c3 = f.NewClient();
        var ok = await HttpHelpers.PostFormAsync(c3, Percorso(link), new Dictionary<string, string>
            { ["Input.Password"] = "nuova-password-lunga", ["Input.Conferma"] = "nuova-password-lunga" });
        Assert.Contains("Password aggiornata", await ok.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Redirect, (await HttpHelpers.LoginAsync(f.NewClient(), "a@test.it", "nuova-password-lunga")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await HttpHelpers.LoginAsync(f.NewClient(), "a@test.it", CorsoWebApplicationFactory.Password)).StatusCode);

        // il link di reset è monouso
        var di_nuovo = await HttpHelpers.PostFormAsync(f.NewClient(), Percorso(link), new Dictionary<string, string>
            { ["Input.Password"] = "altra-password-lunga", ["Input.Conferma"] = "altra-password-lunga" });
        Assert.Contains("non è valido o è scaduto", WebUtility.HtmlDecode(await di_nuovo.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Reset_non_parte_per_studenti_sospesi()
    {
        using var f = new CorsoWebApplicationFactory();
        await f.CreaStudenteAsync("s@test.it", Piano.Base, StatoStudente.Sospeso);
        await HttpHelpers.PostFormAsync(f.NewClient(), "/password-dimenticata", new Dictionary<string, string> { ["Input.Email"] = "s@test.it" });
        Assert.Empty(f.Mail.Sent);
    }

    [Fact]
    public void Durata_dei_link_invito_7_giorni_reset_2_ore()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        var invito = f.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<InvitoTokenProviderOptions>>().Value;
        var reset = f.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<DataProtectionTokenProviderOptions>>().Value;
        Assert.Equal(TimeSpan.FromDays(7), invito.TokenLifespan);
        Assert.Equal(TimeSpan.FromHours(2), reset.TokenLifespan);
    }

    [Fact]
    public async Task Le_pagine_con_token_non_mandano_il_referrer()
    {
        using var f = new CorsoWebApplicationFactory();
        var r = await f.NewClient().GetAsync("/invito?u=" + Guid.NewGuid() + "&t=abc");
        Assert.Equal("no-referrer", string.Join(",", r.Headers.GetValues("Referrer-Policy")));
        Assert.Contains("script-src 'self'", string.Join(" ", r.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", string.Join(",", r.Headers.GetValues("X-Content-Type-Options")));
    }
}

public class StaticAssetsTests
{
    [Theory]
    [InlineData("/lib/hls.js/hls.min.js")]
    [InlineData("/js/player.js")]
    [InlineData("/fonts/inter-variable.woff2")]
    public async Task File_statici_si_servono_anche_ad_anonimi(string url)
    {
        using var f = new CorsoWebApplicationFactory();
        var r = await f.NewClient().GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Css_e_script_blazor_collegati_dalla_pagina_di_accesso_si_servono_ad_anonimi()
    {
        using var f = new CorsoWebApplicationFactory();
        var c = f.NewClient();
        var html = await (await c.GetAsync("/accedi")).Content.ReadAsStringAsync();
        var risorse = Regex.Matches(html, @"(?:href|src)=""([^""]+\.(?:css|js|svg))""").Select(m => m.Groups[1].Value).ToList();
        Assert.True(risorse.Count >= 5, "attesi 3 css, il logo, il favicon e blazor.web.js");
        // blazor.web.js (_framework) nell'host di test non ha i file statici del framework: lo verifica il run reale.
        foreach (var url in risorse.Where(u => !u.Contains("_framework")))
        {
            var r = await c.GetAsync("/" + url.TrimStart('/'));
            Assert.True(r.StatusCode == HttpStatusCode.OK, $"{url} -> {(int)r.StatusCode}");
        }
    }
}
