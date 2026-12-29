using System.Security.Claims;
using GECO.Omni.Cqs.Server.Errori;
using GECO.Omni.Cqs.Server.Sicurezza;
using GECO.Omni.Istruttoria.Persistenza;
using Microsoft.EntityFrameworkCore;

namespace GECO.Omni.Cqs.Server.Registro;

public static class RegistroEndpoints
{
    public static void MappaRegistroEndpoints(this IEndpointRouteBuilder app)
    {
        // docs/architettura/api-integrazione.md §3.4/§4: "revisore, approvatore" — sola lettura del registro. Aggiunto
        // anche 'istruttore' (chi ha condotto l'istruttoria deve poter rispondere di ciò che ha fatto,
        // stesso principio del §4 per correzioni/decisioni) e 'amministratore' (superset dichiarato
        // altrove in questo host, es. CancellaPratica).
        app.MapGet("/api/v1/pratiche/{id}/registro", async (string id, ClaimsPrincipal principal, IIstruttoriaDbContextFactory dbFactory, RegistroPraticaTrail registro, CancellationToken ct) =>
        {
            var tenantId = principal.TenantIdRichiesto();
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var esiste = await db.Pratiche.AnyAsync(p => p.Id == id && p.TenantId == tenantId, ct);
            if (!esiste)
                return ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.PraticaNonTrovata, $"Pratica '{id}' non trovata.");

            var voci = await registro.RegistroAsync(id, ct);
            var integra = await registro.VerificaIntegritaAsync(ct);

            return Results.Ok(new RegistroPraticaDto(
                id, integra,
                voci.Select(v => new VoceRegistroDto(v.Id, v.Timestamp, v.Actor, v.Action, v.Target, v.Outcome)).ToList()));
        })
        .RequireAuthorization(p => p.RequireRole(RuoloValori.Istruttore, RuoloValori.Approvatore, RuoloValori.Revisore, RuoloValori.Amministratore))
        .WithName("OttieniRegistro");
    }
}
