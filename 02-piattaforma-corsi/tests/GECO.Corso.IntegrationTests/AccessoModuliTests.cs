using System.Net;
using GECO.Corso.Domain.Enums;
using GECO.Corso.IntegrationTests.Billing;
using GECO.Corso.IntegrationTests.Infrastructure;
using GECO.Corso.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests;

/// <summary>Accesso senza piano: solo i moduli scelti dall'admin, per intero; tutto il resto non esiste.</summary>
public class AccessoModuliTests
{
    private static Task<Guid> ModuloDi(CorsoWebApplicationFactory f, Guid lezione)
        => f.WithDbAsync((db, _) => db.Lezioni.Where(l => l.Id == lezione).Select(l => l.ModuloId).FirstAsync());

    private static AdminService Admin(CorsoWebApplicationFactory f) => f.Services.GetRequiredService<AdminService>();

    private static async Task<(CorsoWebApplicationFactory F, Guid Dentro, Guid Fuori, Guid Modulo, Guid Studente)> PreparaAsync()
    {
        var f = new CorsoWebApplicationFactory { StripeAbilitato = true };
        _ = f.NewClient();
        var dentro = await f.PreparaLezioneAsync("3.1", pubblicata: true, Piano.Avanzato);   // lezione Avanzato in un modulo concesso
        var fuori = await f.PreparaLezioneAsync("1.1", pubblicata: true, Piano.Starter);     // la più bassa, ma in un modulo non concesso
        var s = await f.CreaStudenteAsync("solo@moduli.it", Piano.Base);
        var modulo = await ModuloDi(f, dentro);
        Assert.Null(await Admin(f).ImpostaModuliAsync(s.Id, [modulo]));
        return (f, dentro, fuori, modulo, s.Id);
    }

    [Fact]
    public async Task Il_modulo_scelto_si_apre_per_intero_e_gli_altri_non_esistono()
    {
        var (f, _, _, _, _) = await PreparaAsync();
        using var __ = f;
        var c = await HttpHelpers.ClientLoggatoAsync(f, "solo@moduli.it");

        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/lezione/3.1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/lezione/1.1")).StatusCode);

        var home = await c.GetStringAsync("/");
        Assert.Contains("href=\"/modulo/3\"", home);
        Assert.DoesNotContain("href=\"/modulo/1\"", home);
        Assert.DoesNotContain("/passa-a/", home);

        var piano = await c.GetAsync("/piano");   // la voce è nel menu di ogni pagina
        Assert.Equal(HttpStatusCode.OK, piano.StatusCode);
        var testo = await piano.Content.ReadAsStringAsync();
        Assert.Contains("ai moduli che trovi", testo);
        Assert.DoesNotContain("/passa-a/", testo);

        var passa = await c.GetAsync("/passa-a/pro");
        Assert.Equal("/piano", passa.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Il_controllo_lato_server_vale_per_ogni_lezione()
    {
        var (f, dentro, fuori, _, id) = await PreparaAsync();
        using var __ = f;
        var utente = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, id.ToString())], "test"));
        await using var scope = f.Services.CreateAsyncScope();
        var access = scope.ServiceProvider.GetRequiredService<LessonAccessService>();

        Assert.True((await access.CheckAsync(utente, dentro)).Consentito);
        Assert.False((await access.CheckAsync(utente, fuori)).Consentito);   // video, allegati, poster e avanzamento passano tutti da qui
    }

    [Fact]
    public async Task Tornando_a_un_piano_dall_admin_i_moduli_scelti_si_azzerano()
    {
        var (f, _, _, _, id) = await PreparaAsync();
        using var __ = f;
        Assert.Null(await Admin(f).CambiaPianoAsync(id, Piano.Starter));

        var c = await HttpHelpers.ClientLoggatoAsync(f, "solo@moduli.it");
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/lezione/1.1")).StatusCode);
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.AccessiModuli.CountAsync()));
    }

    [Fact]
    public async Task Creazione_con_moduli_senza_piano_e_almeno_un_modulo()
    {
        var (f, _, _, modulo, _) = await PreparaAsync();
        using var __ = f;
        var (vuoto, errore) = await Admin(f).CreaStudenteAsync("nuovo@moduli.it", "Nuovo", Piano.Base, []);
        Assert.Null(vuoto);
        Assert.Equal("Scegli almeno un modulo.", errore);

        var (creato, _) = await Admin(f).CreaStudenteAsync("nuovo@moduli.it", "Nuovo", Piano.Base, [modulo]);
        Assert.NotNull(creato);
        var riga = Assert.Single(await Admin(f).ListaStudentiAsync(null, null, "nuovo@"));
        Assert.Equal((true, "3", Piano.Starter), (riga.SoloModuli, riga.Moduli, riga.Piano));
        Assert.Empty(await Admin(f).ListaStudentiAsync(Piano.Starter, null, "nuovo@"));   // non conta come Starter
    }

    [Fact]
    public async Task Se_poi_compra_un_piano_lo_ottiene_e_tiene_i_moduli_gia_concessi()
    {
        var (f, _, _, _, id) = await PreparaAsync();
        using var __ = f;
        var sessione = "{\"id\":\"cs_m\",\"object\":\"checkout.session\",\"mode\":\"payment\",\"amount_total\":29700,\"currency\":\"eur\",\"payment_intent\":\"pi_m\","
                     + "\"customer_details\":{\"email\":\"solo@moduli.it\",\"name\":\"Mario Rossi\"},\"metadata\":{\"app\":\"corso\",\"piano\":\"Starter\"},\"payment_status\":\"paid\",\"status\":\"complete\"}";
        Assert.Equal(HttpStatusCode.OK, (await Webhook.InviaAsync(f.NewClient(), Webhook.Evento("evt_m", "checkout.session.completed", sessione))).StatusCode);

        var s = await f.WithDbAsync((db, _) => db.Users.AsNoTracking().FirstAsync(u => u.Id == id));
        Assert.Equal((false, Piano.Starter), (s.SoloModuli, s.Piano));
        var c = await HttpHelpers.ClientLoggatoAsync(f, "solo@moduli.it");
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/lezione/1.1")).StatusCode);   // dal piano pagato
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/lezione/3.1")).StatusCode);   // dal modulo già concesso
    }
}
