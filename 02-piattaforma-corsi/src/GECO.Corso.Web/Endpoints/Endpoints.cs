using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure;
using GECO.Corso.Infrastructure.Content;
using GECO.Corso.Infrastructure.Persistence;
using GECO.Corso.Infrastructure.Services;
using GECO.Corso.Infrastructure.Video;
using GECO.Corso.Web.Billing;
using GECO.Corso.Web.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GECO.Corso.Web.Endpoints;

public record AvanzamentoRequest(Guid LezioneId, int Posizione);

public static class CorsoEndpoints
{
    public static void MapCorsoEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", async (CorsoDbContext db) =>
            await db.Database.CanConnectAsync() ? Results.Ok("ok") : Results.StatusCode(503))
            .AllowAnonymous();

        // Il token sta nel path: gli URI relativi delle playlist HLS restano sotto lo stesso token.
        app.MapGet("/video/{token}/{**file}", async (
            string token, string file, HttpContext http,
            VideoTokenService tokens, LessonAccessService access, IOptions<CorsoOptions> opt) =>
        {
            if (!tokens.TryValidate(token, out var dati)) return Results.StatusCode(403);
            if (LessonAccessService.UserId(http.User) != dati.StudenteId) return Results.StatusCode(403);

            var acc = await access.CheckAsync(http.User, dati.LezioneId, http.RequestAborted);
            if (!acc.Consentito) return Results.StatusCode(403);

            var path = VideoPathGuard.RisolviVideo(opt.Value.VideoRoot, acc.CartellaHls, file);
            if (path is null || !File.Exists(path)) return Results.NotFound();

            var playlist = path.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);
            http.Response.Headers.CacheControl = playlist ? "private, no-cache" : "private, max-age=3600";
            return Results.File(path, VideoPathGuard.ContentType(path), enableRangeProcessing: true);
        }).RequireAuthorization().DisableAntiforgery();

        // Poster delle lezioni: stesso controllo di accesso del video (niente immagini di lezioni bloccate o non pubblicate).
        app.MapGet("/poster/{numero}", async (
            string numero, HttpContext http, CorsoDbContext db, LessonAccessService access, PosterService poster) =>
        {
            var lez = await db.Lezioni.AsNoTracking().Where(l => l.Numero == numero).Select(l => new { l.Id, l.Cartella }).FirstOrDefaultAsync(http.RequestAborted);
            if (lez is null) return Results.NotFound();
            var path = poster.Percorso(lez.Cartella);
            if (path is null) return Results.NotFound();
            var acc = await access.CheckAsync(http.User, lez.Id, http.RequestAborted);
            if (!acc.Consentito) return Results.StatusCode(403);
            http.Response.Headers.CacheControl = "private, max-age=86400";   // l'indirizzo porta la data del file (?v=): se cambia, cambia anche l'indirizzo
            return Results.File(path, "image/jpeg");
        }).RequireAuthorization().DisableAntiforgery();

        // Copertina del modulo: la vede ogni utente con l'accesso (anche per i moduli del piano superiore: fa da vetrina).
        app.MapGet("/copertina/{codice}", async (string codice, HttpContext http, CorsoDbContext db, PercorsiLezione percorsi) =>
        {
            var nome = await db.Moduli.AsNoTracking().Where(m => m.Codice == codice).Select(m => m.Copertina).FirstOrDefaultAsync(http.RequestAborted);
            if (!PercorsiLezione.CopertinaOk(nome)) return Results.NotFound();
            var path = percorsi.CopertinaFile(nome!);
            if (!File.Exists(path)) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.File(path, nome!.EndsWith(".png") ? "image/png" : nome.EndsWith(".webp") ? "image/webp" : "image/jpeg");
        }).RequireAuthorization().DisableAntiforgery();

        app.MapGet("/allegati/{id:guid}", async (
            Guid id, HttpContext http, CorsoDbContext db, LessonAccessService access, IOptions<CorsoOptions> opt, TimeProvider time) =>
        {
            var all = await db.Allegati.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, http.RequestAborted);
            if (all is null) return Results.NotFound();

            var acc = await access.CheckAsync(http.User, all.LezioneId, http.RequestAborted);
            if (!acc.Consentito) return Results.StatusCode(403);

            var path = VideoPathGuard.RisolviAllegato(opt.Value.AllegatiRoot, all.PercorsoRelativo);
            if (path is null || !File.Exists(path)) return Results.NotFound();

            db.Eventi.Add(Evento.Create(TipoEvento.Download, time.GetUtcNow().UtcDateTime,
                LessonAccessService.UserId(http.User), all.LezioneId, all.NomeFileDownload));
            await db.SaveChangesAsync(http.RequestAborted);

            return Results.File(path, "application/octet-stream", all.NomeFileDownload, enableRangeProcessing: true);
        }).RequireAuthorization().DisableAntiforgery();

        app.MapPost("/api/avanzamento", async (
            AvanzamentoRequest req, HttpContext http, IAntiforgery af,
            CorsoDbContext db, LessonAccessService access, ProgressService progress) =>
        {
            if (!await CsrfOkAsync(af, http)) return Results.BadRequest();
            var acc = await access.CheckAsync(http.User, req.LezioneId, http.RequestAborted);
            if (!acc.Consentito) return Results.StatusCode(403);
            // Anteprima admin: non si tiene traccia dell'avanzamento di lezioni non accessibili per piano.
            if (acc.Stato != GECO.Corso.Domain.StatoAccesso.Accessibile) return Results.NoContent();

            var lezione = await db.Lezioni.FirstAsync(l => l.Id == req.LezioneId, http.RequestAborted);
            await progress.RecordAsync(LessonAccessService.UserId(http.User)!.Value, lezione, req.Posizione, http.RequestAborted);
            return Results.NoContent();
        }).RequireAuthorization().DisableAntiforgery();

        // Telemetria del lettore: come si guarda un video (intervalli, salti, pause, buffering).
        app.MapPost("/api/telemetria", async (
            TelemetriaInput req, HttpContext http, IAntiforgery af, LessonAccessService access, TelemetriaService tel) =>
        {
            if (!await CsrfOkAsync(af, http)) return Results.BadRequest();
            var acc = await access.CheckAsync(http.User, req.LezioneId, http.RequestAborted);
            if (!acc.Consentito) return Results.StatusCode(403);
            return await tel.RegistraAsync(LessonAccessService.UserId(http.User)!.Value, req, http.RequestAborted)
                ? Results.NoContent() : Results.BadRequest();
        }).RequireAuthorization().DisableAntiforgery();

        app.MapPost("/api/lezioni/{id:guid}/completa", async (
            Guid id, HttpContext http, IAntiforgery af,
            CorsoDbContext db, LessonAccessService access, ProgressService progress) =>
        {
            if (!await CsrfOkAsync(af, http)) return Results.BadRequest();
            var acc = await access.CheckAsync(http.User, id, http.RequestAborted);
            if (!acc.Consentito) return Results.StatusCode(403);
            if (acc.Stato != GECO.Corso.Domain.StatoAccesso.Accessibile) return Results.NoContent();

            var lezione = await db.Lezioni.FirstAsync(l => l.Id == id, http.RequestAborted);
            await progress.MarkCompleteAsync(LessonAccessService.UserId(http.User)!.Value, lezione, http.RequestAborted);
            return Results.NoContent();
        }).RequireAuthorization().DisableAntiforgery();

        // Consegna del test di una lezione: si corregge qui, poi si torna alla pagina del test con la correzione.
        app.MapPost("/test/{lezioneId:guid}", async (Guid lezioneId, HttpContext http, IAntiforgery af, TestService test, CorsoDbContext db) =>
        {
            if (!await CsrfOkAsync(af, http)) return Results.BadRequest();
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            var scelte = new Dictionary<Guid, int>();
            foreach (var campo in form)
                if (campo.Key.StartsWith("d_") && Guid.TryParse(campo.Key[2..], out var d) && int.TryParse(campo.Value, out var v)) scelte[d] = v;
            var prova = await test.ConsegnaAsync(http.User, lezioneId, scelte, http.RequestAborted);
            if (prova is null) return Results.StatusCode(403);
            var numero = await db.Lezioni.Where(l => l.Id == lezioneId).Select(l => l.Numero).FirstAsync(http.RequestAborted);
            return Results.Redirect($"/lezione/{Uri.EscapeDataString(numero)}/test?prova={prova.Id}");
        }).RequireAuthorization().DisableAntiforgery();

        app.MapPost("/attestato/emetti", async (HttpContext http, IAntiforgery af, AttestatoService attestati) =>
        {
            if (!await CsrfOkAsync(af, http)) return Results.BadRequest();
            if (LessonAccessService.UserId(http.User) is not { } id) return Results.StatusCode(403);
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            var (_, errore) = await attestati.EmettiAsync(id, form["nome"].ToString(), http.RequestAborted);
            return Results.Redirect(errore is null ? "/attestato" : "/attestato?errore=nome");
        }).RequireAuthorization().DisableAntiforgery();

        // Il PDF lo scarica il titolare (o l'admin). Chi ha solo il codice può verificarlo su /verifica/{codice}.
        app.MapGet("/attestato/{codice}.pdf", async (string codice, HttpContext http, AttestatoService attestati, IOptions<CorsoOptions> opt) =>
        {
            var a = await attestati.PerCodiceAsync(codice, http.RequestAborted);
            if (a is null || (a.StudenteId != LessonAccessService.UserId(http.User) && !http.User.IsInRole("Admin"))) return Results.NotFound();
            var pdf = AttestatoPdf.Genera(a, $"{opt.Value.BaseUrl.TrimEnd('/')}/verifica/{a.Codice}");
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.File(pdf, "application/pdf", $"attestato-{a.Codice}.pdf");
        }).RequireAuthorization().DisableAntiforgery();

        // Webhook Stripe: niente cookie, la protezione è la firma del payload (Stripe-Signature).
        // 404 se i pagamenti non sono abilitati; 400 se la firma non torna; 200 per duplicati e eventi non nostri.
        // Dati di una lezione in CSV (una riga ogni 5 secondi di video), per analizzarli altrove.
        app.MapGet("/admin/api/analisi/csv/{numero}", async (string numero, bool? interni, GECO.Corso.Infrastructure.Services.AnalisiService analisi) =>
        {
            var csv = await analisi.CsvLezioneAsync(numero, interni == true);
            return csv.Length == 0 ? Results.NotFound() : Results.File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"lezione-{numero}.csv");
        }).RequireAuthorization("Admin");

        // Pagamenti in CSV per la contabilità.
        app.MapGet("/admin/api/pagamenti.csv", async (AdminService admin) =>
        {
            var csv = await admin.PagamentiCsvAsync();
            var bytes = System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray();
            return Results.File(bytes, "text/csv; charset=utf-8", $"pagamenti-{DateTime.UtcNow:yyyyMMdd}.csv");
        }).RequireAuthorization("Admin");

        // Link pubblico di vendita: /acquista/base, /acquista/avanzato, /acquista/pro. Crea una sessione Stripe e rimanda lì.
        app.MapGet("/acquista/{piano}", async (string piano, string? email, HttpContext http, IBillingService billing, AnalisiRegistro registro, ILoggerFactory lf, CancellationToken ct) =>
        {
            if (!PianoSlug.TryParse(piano, out var p)) return Results.Redirect("/acquista");
            if (!billing.IsEnabled) return Results.Redirect("/acquista?esito=non-attivo");
            if (!System.Text.RegularExpressions.Regex.IsMatch(http.Request.Headers.UserAgent.ToString(), "bot|crawl|spider|preview|curl|wget|python", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                await registro.ContaAsync("vetrina:clic:" + PianoSlug.Of(p));
            // Link mandato dopo una call: ?email= precompila (e blocca) l'email nel pagamento, così l'account nasce con quella. Un'email non valida si ignora.
            var mail = email is { Length: > 0 and <= 254 } e && System.Net.Mail.MailAddress.TryCreate(e.Trim(), out var ma) && ma.Address == e.Trim() ? e.Trim() : null;
            try { return Results.Redirect((await billing.CreateSalesCheckoutAsync(p, mail, ct)).Url); }
            catch (Exception ex)
            {
                lf.CreateLogger("Vetrina").LogWarning(ex, "Checkout pubblico non creato per il piano {Piano}", p);
                return Results.Redirect("/acquista?esito=errore");
            }
        }).AllowAnonymous().DisableAntiforgery();

        // Link firmato dell'admin: un piano o ore di consulenza, con l'eventuale sconto in euro. Il codice non si può modificare né prolungare.
        app.MapGet("/ordine/{token}", async (string token, LinkFirmatoService link, IBillingService billing, SaldoService saldo, AnalisiRegistro registro, ILoggerFactory lf, CancellationToken ct) =>
        {
            var ordine = link.Verifica(token);
            if (ordine is null) return Results.Redirect("/acquista?esito=link-non-valido");
            if (!billing.IsEnabled) return Results.Redirect("/acquista?esito=non-attivo");
            try
            {
                if (ordine.Tipo == TipoOrdine.Saldo)
                {
                    // il residuo si calcola sui dati veri dell'abbonamento: se non c'è più nulla da saldare il link non serve
                    var r = await saldo.PerAbbonamentoAsync(ordine.Nota ?? "", ct);
                    if (r is null) return Results.Redirect("/acquista?esito=link-non-valido");
                    var ls = await billing.CreateSaldoCheckoutAsync(r.Abbonamento.Email, r.Abbonamento.StudenteId, r.Abbonamento.Piano, r.ImportoCentesimi,
                        r.Abbonamento.Valuta, r.RateResidue, r.Abbonamento.StripeSubscriptionId, ct);
                    await registro.ContaAsync("saldo:aperto");
                    return Results.Redirect(ls.Url);
                }
                var l = await billing.CreateOrderCheckoutAsync(ordine, ct);
                await registro.ContaAsync("ordine:aperto");
                return Results.Redirect(l.Url);
            }
            catch (Exception ex)
            {
                lf.CreateLogger("Ordine").LogWarning(ex, "Pagamento dell'ordine non creato ({Tipo})", ordine.Tipo);
                return Results.Redirect("/acquista?esito=errore");
            }
        }).AllowAnonymous().DisableAntiforgery();

        // Saldo del residuo di chi paga a rate: un solo pagamento, poi le rate non vengono più addebitate.
        app.MapGet("/saldo", async (HttpContext http, IBillingService billing, UserManager<Studente> users, SaldoService saldo, ILoggerFactory lf, CancellationToken ct) =>
        {
            var s = await users.GetUserAsync(http.User);
            if (s is null || s.Email is null) return Results.Redirect("/piano");
            if (!billing.IsEnabled) return Results.Redirect("/piano?esito=non-attivo");
            var r = await saldo.PerStudenteAsync(s.Id, ct);
            if (r is null) return Results.Redirect("/piano");
            try
            {
                var l = await billing.CreateSaldoCheckoutAsync(s.Email, s.Id, r.Abbonamento.Piano, r.ImportoCentesimi, r.Abbonamento.Valuta, r.RateResidue, r.Abbonamento.StripeSubscriptionId, ct);
                return Results.Redirect(l.Url);
            }
            catch (Exception ex)
            {
                lf.CreateLogger("Saldo").LogWarning(ex, "Checkout del saldo non creato");
                return Results.Redirect("/piano?esito=errore");
            }
        }).RequireAuthorization().DisableAntiforgery();

        // Passaggio di piano di uno studente: paga solo la differenza.
        app.MapGet("/passa-a/{piano}", async (string piano, HttpContext http, IBillingService billing, UserManager<Studente> users, CreditoRateService credito, AnalisiRegistro registro, ILoggerFactory lf, CancellationToken ct) =>
        {
            if (!PianoSlug.TryParse(piano, out var a)) return Results.Redirect("/piano");
            var s = await users.GetUserAsync(http.User);
            if (s is null || s.Stato != StatoStudente.Attivo || s.Email is null) return Results.Redirect("/piano");
            if (s.SoloModuli || (int)a <= (int)s.Piano) return Results.Redirect("/piano");   // senza piano non c'è una differenza da pagare
            if (!billing.IsEnabled) return Results.Redirect("/piano?esito=non-attivo");
            await registro.UpsellClicAsync(s.Id, PianoSlug.Of(a));
            try
            {
                // chi paga a rate non perde quello che ha già versato: lo scaliamo dal prezzo del piano nuovo
                var c = await credito.DiAsync(s.Id, ct);
                var link = c is null
                    ? await billing.CreateUpgradeCheckoutAsync(s.Email, s.Id, s.Piano, a, ct)
                    : await billing.CreateUpgradeConCreditoAsync(s.Email, s.Id, s.Piano, a, c.Pagato, c.SubscriptionId, ct);
                return Results.Redirect(link.Url);
            }
            catch (Exception ex)
            {
                lf.CreateLogger("Upgrade").LogWarning(ex, "Checkout di passaggio non creato ({Da} -> {A})", s.Piano, a);
                return Results.Redirect("/piano?esito=errore");
            }
        }).RequireAuthorization().DisableAntiforgery();

        app.MapPost("/stripe/webhook", async (
            HttpRequest request, StripeWebhookHandler handler, IOptions<StripeOptions> stripe, ILogger<StripeWebhookHandler> log, CancellationToken ct) =>
        {
            if (!stripe.Value.Enabled) return Results.NotFound();

            using var reader = new StreamReader(request.Body);
            var payload = await reader.ReadToEndAsync(ct);
            try
            {
                await handler.HandleAsync(payload, request.Headers["Stripe-Signature"].ToString(), ct);
                return Results.Ok();
            }
            catch (Stripe.StripeException ex)
            {
                log.LogWarning("Stripe webhook: firma o payload non validi ({Messaggio})", ex.Message);
                return Results.BadRequest();
            }
        }).AllowAnonymous().DisableAntiforgery();

        app.MapPost("/esci", async (HttpContext http, IAntiforgery af, SignInManager<Studente> sm, CorsoDbContext db, TimeProvider time) =>
        {
            if (!await CsrfOkAsync(af, http)) return Results.BadRequest();
            var id = LessonAccessService.UserId(http.User);
            await sm.SignOutAsync();
            db.Eventi.Add(Evento.Create(TipoEvento.Logout, time.GetUtcNow().UtcDateTime, id));
            await db.SaveChangesAsync();
            return Results.Redirect("/accedi");
        }).AllowAnonymous().DisableAntiforgery();
    }

    private static async Task<bool> CsrfOkAsync(IAntiforgery af, HttpContext http)
    {
        try { await af.ValidateRequestAsync(http); return true; }
        catch (AntiforgeryValidationException) { return false; }
    }
}
