using System.Security.Claims;
using GECO.Omni.Cqs.Server.Errori;
using GECO.Omni.Cqs.Server.Sicurezza;

namespace GECO.Omni.Cqs.Server.Decisioni;

public static class DecisioniEndpoints
{
    public static void MappaDecisioniEndpoints(this IEndpointRouteBuilder app)
    {
        var gruppo = app.MapGroup("/api/v1/pratiche/{id}/decisioni").RequireAuthorization();

        gruppo.MapPost("/", async (string id, CreaDecisioneRequest richiesta, ClaimsPrincipal principal, DecisioniRepository repo, CancellationToken ct) =>
        {
            var tenantId = principal.TenantIdRichiesto();
            var ruolo = principal.FindFirstValue(ClaimTypes.Role) ?? "";
            var risultato = await repo.DecidiAsync(tenantId, id, richiesta, principal.Identity?.Name ?? "sconosciuto", ruolo, ct);

            return risultato.Status == StatusCodes.Status201Created
                ? Results.Created($"/api/v1/pratiche/{id}/decisioni/{risultato.Decisione!.Id}", risultato.Decisione)
                : ProblemaHttp.Risultato(risultato.Status, risultato.Codice!, risultato.Dettaglio!);
        })
        .RequireAuthorization(p => p.RequireRole(RuoloValori.Istruttore, RuoloValori.Approvatore))
        .WithName("Decidi");

        gruppo.MapGet("/", async (string id, ClaimsPrincipal principal, DecisioniRepository repo, CancellationToken ct) =>
        {
            var (praticaTrovata, decisioni) = await repo.ElencaAsync(principal.TenantIdRichiesto(), id, ct);
            return praticaTrovata
                ? Results.Ok(decisioni)
                : ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.PraticaNonTrovata, $"Pratica '{id}' non trovata.");
        })
        .RequireAuthorization(p => p.RequireRole(RuoloValori.Istruttore, RuoloValori.Approvatore, RuoloValori.Revisore))
        .WithName("ElencaDecisioni");
    }
}
