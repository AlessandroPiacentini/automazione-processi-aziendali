using GECO.Omni.Cqs.Server.Errori;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Cqs.Server.Sicurezza;

internal sealed record RichiestaAccesso(string NomeUtente, string Password);
internal sealed record RispostaAccesso(string AccessToken, DateTime ScadeIl, string TenantId, string Ruolo);

public static class AccessoEndpoints
{
    public static void MappaAccessoEndpoints(this IEndpointRouteBuilder app)
    {
        // Senza autenticazione per costruzione: è l'endpoint che LA produce. Rate limit lasciato a
        // F3.x successivo (non un criterio di accettazione di questo WP) — dichiarato, non dimenticato.
        app.MapPost("/api/v1/auth/accedi", (RichiestaAccesso richiesta, IOptions<OpzioniAutenticazione> opzioni, EmettitoreToken emettitore) =>
        {
            var utente = opzioni.Value.Utenti.FirstOrDefault(u => u.NomeUtente == richiesta.NomeUtente);
            if (utente is null || !PasswordHasherPoc.Verifica(utente.HashPassword, richiesta.Password))
                return ProblemaHttp.Risultato(StatusCodes.Status401Unauthorized, "CREDENZIALI_NON_VALIDE", "Nome utente o password non validi.");

            var token = emettitore.Emetti(utente);
            var risposta = new RispostaAccesso(token, DateTime.UtcNow.AddMinutes(opzioni.Value.DurataTokenMinuti), utente.TenantId, utente.Ruolo);
            return Results.Ok(risposta);
        })
        .WithName("Accedi")
        .Produces<RispostaAccesso>()
        .ProducesProblem(StatusCodes.Status401Unauthorized);
    }
}
