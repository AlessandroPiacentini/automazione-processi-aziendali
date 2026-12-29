using GECO.Corso.Infrastructure.Content;
using Microsoft.AspNetCore.Http.Features;

namespace GECO.Corso.Web.Endpoints;

/// <summary>
/// Caricamento di video, sottotitoli e allegati dal pannello. Solo admin. I file arrivano come corpo grezzo della richiesta
/// (XHR dal browser, con barra di avanzamento) e vanno su disco in streaming: niente buffer in memoria, niente SignalR.
/// Difesa da CSRF: cookie SameSite=Lax + intestazione personalizzata, che un altro sito non può aggiungere senza permesso CORS.
/// </summary>
public static class ContenutiEndpoints
{
    public const string Intestazione = "X-Corso-Upload";

    public static void MapContenutiEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/admin/api/lezioni").RequireAuthorization("Admin").DisableAntiforgery();

        app.MapPost("/admin/api/moduli/{id:guid}/copertina", async (Guid id, HttpContext http, ContenutiService contenuti) =>
        {
            if (Rifiuta(http, out var no)) return no!;
            Limite(http, ContenutiService.MaxCopertinaByte + 1024);
            return Risposta(await contenuti.SalvaCopertinaAsync(id, Nome(http), http.Request.Body));
        }).RequireAuthorization("Admin").DisableAntiforgery();

        g.MapPost("/{id:guid}/video", async (Guid id, HttpContext http, ConversioneService conv) =>
        {
            if (Rifiuta(http, out var no)) return no!;
            Limite(http, null); // il limite lo applica il servizio (8 GB)
            var r = await conv.SalvaVideoAsync(id, Nome(http), http.Request.Body, http.Request.ContentLength, http.RequestAborted);
            return Risposta(r);
        });

        g.MapPost("/{id:guid}/copertina", async (Guid id, HttpContext http, ContenutiService contenuti) =>
        {
            if (Rifiuta(http, out var no)) return no!;
            Limite(http, ContenutiService.MaxCopertinaByte + 1024);
            return Risposta(await contenuti.SalvaCopertinaLezioneAsync(id, Nome(http), http.Request.Body));
        });

        g.MapPost("/{id:guid}/sottotitoli", async (Guid id, HttpContext http, ContenutiService contenuti) =>
        {
            if (Rifiuta(http, out var no)) return no!;
            return Risposta(await contenuti.SalvaSottotitoliAsync(id, http.Request.Body));
        });

        g.MapPost("/{id:guid}/allegati", async (Guid id, HttpContext http, ContenutiService contenuti) =>
        {
            if (Rifiuta(http, out var no)) return no!;
            Limite(http, ContenutiService.MaxAllegatoByte + 1024);
            return Risposta(await contenuti.AggiungiAllegatoAsync(id, Nome(http), http.Request.Body));
        });
    }

    /// <summary>Alza il limite di Kestrel per questa richiesta (di default 30 MB). Nei test il server finto non lo permette: si ignora.</summary>
    private static void Limite(HttpContext http, long? max)
    {
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } f) f.MaxRequestBodySize = max;
    }

    private static bool Rifiuta(HttpContext http, out IResult? risposta)
    {
        risposta = http.Request.Headers[Intestazione] != "1"
            ? Results.BadRequest(new { errore = "Richiesta non valida." })
            : null;
        return risposta is not null;
    }

    private static string Nome(HttpContext http)
        => Uri.UnescapeDataString(http.Request.Headers["X-File-Name"].ToString());

    private static IResult Risposta(Esito e)
        => e.Ok ? Results.Ok(new { ok = true }) : Results.BadRequest(new { errore = e.Errore });
}
