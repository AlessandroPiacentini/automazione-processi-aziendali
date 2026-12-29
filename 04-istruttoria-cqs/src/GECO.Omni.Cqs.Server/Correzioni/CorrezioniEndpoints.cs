using System.Security.Claims;
using GECO.Omni.Cqs.Server.Errori;
using GECO.Omni.Cqs.Server.Sicurezza;

namespace GECO.Omni.Cqs.Server.Correzioni;

public static class CorrezioniEndpoints
{
    public static void MappaCorrezioniEndpoints(this IEndpointRouteBuilder app)
    {
        var gruppo = app.MapGroup("/api/v1/pratiche/{id}/correzioni").RequireAuthorization();

        gruppo.MapPost("/", async (string id, CreaCorrezioneRequest richiesta, ClaimsPrincipal principal, CorrezioniRepository repo, HttpRequest http) =>
        {
            var tenantId = principal.TenantIdRichiesto();
            var risultato = await repo.CorreggiAsync(tenantId, id, richiesta, principal.Identity?.Name ?? "sconosciuto", http.HttpContext!.RequestAborted);

            if (risultato.Status == StatusCodes.Status202Accepted)
                return Results.Accepted($"/api/v1/pratiche/{id}/istruttorie/{risultato.EsecuzioneId}", new CorrezioneAccettataDto(risultato.EsecuzioneId!));

            return ProblemaHttp.Risultato(risultato.Status, risultato.Codice!, risultato.Dettaglio!);
        })
        .RequireAuthorization(p => p.RequireRole(RuoloValori.Istruttore))
        .WithName("CorreggiCampo");

        gruppo.MapGet("/", async (string id, ClaimsPrincipal principal, CorrezioniRepository repo, CancellationToken ct) =>
        {
            var (praticaTrovata, correzioni) = await repo.ElencaAsync(principal.TenantIdRichiesto(), id, ct);
            return praticaTrovata
                ? Results.Ok(correzioni)
                : ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.PraticaNonTrovata, $"Pratica '{id}' non trovata.");
        })
        .RequireAuthorization(p => p.RequireRole(RuoloValori.Istruttore, RuoloValori.Approvatore, RuoloValori.Revisore))
        .WithName("ElencaCorrezioni");
    }
}
