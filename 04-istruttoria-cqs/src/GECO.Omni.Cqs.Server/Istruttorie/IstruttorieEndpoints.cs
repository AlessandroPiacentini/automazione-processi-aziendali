using System.Net.ServerSentEvents;
using System.Security.Claims;
using GECO.Omni.Cqs.Server.Errori;
using GECO.Omni.Cqs.Server.Esportazione;
using GECO.Omni.Cqs.Server.Sicurezza;
using GECO.Omni.Istruttoria.Core.Definizioni;
using GECO.Omni.Istruttoria.Persistenza;
using GECO.Omni.Istruttoria.Persistenza.Modello;
using Microsoft.EntityFrameworkCore;

namespace GECO.Omni.Cqs.Server.Istruttorie;

public static class IstruttorieEndpoints
{
    public static void MappaIstruttorieEndpoints(this IEndpointRouteBuilder app)
    {
        var gruppo = app.MapGroup("/api/v1/pratiche/{id}").RequireAuthorization();

        gruppo.MapPost("/istruttorie", async (string id, ClaimsPrincipal principal, IIstruttoriaDbContextFactory dbFactory, IstruttoriaQueue coda, IdempotencyStoreInMemoria idem, HttpRequest http, CancellationToken ct) =>
        {
            var tenantId = principal.TenantIdRichiesto();
            return await Idempotenza.EseguiAsync(http, idem, tenantId, new { id }, async () =>
            {
                await using var db = await dbFactory.CreateDbContextAsync(ct);
                var pratica = await db.Pratiche.FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId, ct);
                if (pratica is null)
                    return ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.PraticaNonTrovata, $"Pratica '{id}' non trovata.");
                if (pratica.Stato == StatoPraticaValori.InElaborazione)
                    return ProblemaHttp.Risultato(StatusCodes.Status409Conflict, CodiceErrore.IstruttoriaGiaInCorso, $"Pratica '{id}' ha già un'istruttoria in corso.");
                // F3.4/architettura §6: "una pratica Decisa non si modifica più" — stato terminale, come
                // 'cancellata'. Bug reale trovato scrivendo i test di F3.4: fino a qui questo controllo
                // esisteva solo per 'in-elaborazione', non per i due stati davvero terminali.
                if (pratica.Stato is StatoPraticaValori.Decisa or StatoPraticaValori.Cancellata)
                    return ProblemaHttp.Risultato(StatusCodes.Status409Conflict, CodiceErrore.PraticaNonModificabile, $"Pratica '{id}' è in stato '{pratica.Stato}', non modificabile.");

                var numeroPrecedente = await db.Esecuzioni.Where(e => e.PraticaId == id).Select(e => (int?)e.Numero).MaxAsync(ct) ?? 0;
                var esecuzione = new EsecuzioneEntity
                {
                    Id = Guid.NewGuid().ToString("N"),
                    PraticaId = id,
                    Numero = numeroPrecedente + 1,
                    Tipo = "completa",
                    AvviataIl = DateTimeOffset.UtcNow,
                    Stato = "in-coda",
                };
                db.Esecuzioni.Add(esecuzione);
                pratica.Stato = StatoPraticaValori.InElaborazione;
                pratica.VersioneRiga++;
                await db.SaveChangesAsync(ct);

                await coda.AccodaAsync(new IstruttoriaJob(tenantId, id, esecuzione.Id), ct);
                return Results.Accepted($"/api/v1/pratiche/{id}/istruttorie/{esecuzione.Id}", new AvviaIstruttoriaResponseDto(esecuzione.Id));
            });
        })
        .RequireAuthorization(p => p.RequireRole(RuoloValori.Istruttore, RuoloValori.Sistema))
        .WithName("AvviaIstruttoria");

        gruppo.MapGet("/istruttorie/{esec}", async (string id, string esec, ClaimsPrincipal principal, IIstruttoriaDbContextFactory dbFactory, CancellationToken ct) =>
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var esecuzione = await db.Esecuzioni.FirstOrDefaultAsync(e => e.Id == esec && e.PraticaId == id, ct);
            if (esecuzione is null || !await EsisteEEPraticaDelTenantAsync(db, id, principal.TenantIdRichiesto(), ct))
                return ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.EsecuzioneNonTrovata, $"Esecuzione '{esec}' non trovata.");

            return Results.Ok(new EsecuzioneDto(esecuzione.Id, esecuzione.Numero, esecuzione.Tipo, esecuzione.Stato, esecuzione.AvviataIl, esecuzione.ConclusaIl));
        })
        .WithName("OttieniEsecuzione");

        gruppo.MapGet("/eventi", async (string id, HttpContext http, ClaimsPrincipal principal, IIstruttoriaDbContextFactory dbFactory, EventiEsecuzioneStore eventi, CancellationToken ct) =>
        {
            var tenantId = principal.TenantIdRichiesto();
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            if (!await EsisteEEPraticaDelTenantAsync(db, id, tenantId, ct))
            {
                IResult nonTrovata = Results.NotFound();
                return nonTrovata;
            }

            // Nessuna esecuzione ancora avviata: stream vuoto che si chiude subito (non un errore — un
            // client che apre la connessione appena dopo aver creato la pratica è un caso legittimo).
            var ultimaEsecuzione = await db.Esecuzioni.Where(e => e.PraticaId == id).OrderByDescending(e => e.Numero).FirstOrDefaultAsync(ct);
            if (ultimaEsecuzione is null)
            {
                IResult vuoto = TypedResults.ServerSentEvents(AsyncEnumerable.Empty<SseItem<string>>());
                return vuoto;
            }

            long dopoId = 0;
            if (http.Request.Headers.TryGetValue("Last-Event-ID", out var lastEventId) && long.TryParse(lastEventId, out var parsed))
                dopoId = parsed;
            else if (long.TryParse(http.Request.Query["dopo"], out var daQuery))
                dopoId = daQuery;

            IResult flusso = TypedResults.ServerSentEvents(FlussoEventiAsync(ultimaEsecuzione.Id, eventi, dopoId, ct));
            return flusso;
        })
        .WithName("EventiEsecuzione");

        gruppo.MapGet("/esito", async (string id, ClaimsPrincipal principal, IIstruttoriaDbContextFactory dbFactory, FileSystemDefinizioneStore definizioneStore, CancellationToken ct) =>
        {
            var tenantId = principal.TenantIdRichiesto();
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var pratica = await db.Pratiche.FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId, ct);
            if (pratica is null)
                return ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.PraticaNonTrovata, $"Pratica '{id}' non trovata.");

            var definizione = await definizioneStore.OttieniAsync(pratica.DefinizioneId, ct);
            var busta = await EsportazioneEsitoBuilder.CostruisciAsync(db, tenantId, id, definizione?.Schema, ct);
            if (busta is null)
                return ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.EsitoNonDisponibile, "Nessun esito disponibile — nessuna istruttoria conclusa per questa pratica.");

            // Il naming policy globale (Program.cs) omette anche le proprietà null
            // (JsonIgnoreCondition.WhenWritingNull, pensato per snellire le altre risposte) — ma lo
            // schema di esportazione RICHIEDE che "decisione" sia sempre presente, null o no
            // (additionalProperties:false + "decisione" fra i required): qui serve esplicitamente
            // senza quell'omissione, solo per questa busta.
            return Results.Json(busta, EsportazioneJson.Opzioni);
        })
        .WithName("OttieniEsito");

        // F3.11 (06-misurazione-poc.md §3.6, "tempo operatore"): la UI lo chiama alla prima apertura
        // della schermata esito per una data esecuzione — mai prodotto dalla pipeline stessa (non è un
        // evento di esecuzione, è un fatto lato operatore).
        gruppo.MapPost("/esito/aperto", async (string id, ClaimsPrincipal principal, IIstruttoriaDbContextFactory dbFactory, GECO.Omni.Cqs.Server.Registro.RegistroPraticaTrail registro, CancellationToken ct) =>
        {
            var tenantId = principal.TenantIdRichiesto();
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var pratica = await db.Pratiche.FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId, ct);
            if (pratica is null)
                return ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.PraticaNonTrovata, $"Pratica '{id}' non trovata.");

            var ultimaEsecuzione = await db.Esecuzioni.Where(e => e.PraticaId == id).OrderByDescending(e => e.Numero).FirstOrDefaultAsync(ct);
            if (ultimaEsecuzione is null)
                return ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.EsitoNonDisponibile, "Nessuna esecuzione su cui registrare l'apertura.");

            await registro.RegistraEsitoApertoAsync(id, ultimaEsecuzione.Id, principal.Identity?.Name ?? "sconosciuto", ct);
            return Results.NoContent();
        })
        .WithName("RegistraEsitoAperto");
    }

    private static async Task<bool> EsisteEEPraticaDelTenantAsync(IstruttoriaDbContext db, string praticaId, string tenantId, CancellationToken ct) =>
        await db.Pratiche.AnyAsync(p => p.Id == praticaId && p.TenantId == tenantId, ct);

    private static async IAsyncEnumerable<SseItem<string>> FlussoEventiAsync(string esecuzioneId, EventiEsecuzioneStore eventi, long dopoId, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var ultimoId = dopoId;
        var concluso = false;
        while (!ct.IsCancellationRequested && !concluso)
        {
            var nuovi = await eventi.LeggiDopoAsync(esecuzioneId, ultimoId, ct);
            foreach (var evento in nuovi)
            {
                ultimoId = evento.Id;
                yield return new SseItem<string>(evento.DatiJson, evento.Tipo) { EventId = evento.Id.ToString() };
                if (evento.Tipo == "fine")
                    concluso = true;
            }
            if (!concluso)
                await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
        }
    }
}
