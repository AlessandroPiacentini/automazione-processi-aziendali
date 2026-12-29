using GECO.Omni.Istruttoria.Persistenza;
using Microsoft.EntityFrameworkCore;

namespace GECO.Omni.Cqs.Server.Salute;

/// <summary>docs/architettura/api-integrazione.md §3.6 — senza autenticazione, senza dettagli sensibili.</summary>
public static class SaluteEndpoints
{
    public static void MappaSaluteEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health/live", () => Results.Ok(new { stato = "vivo" }))
            .AllowAnonymous()
            .WithName("SaluteVivo");

        app.MapGet("/health/ready", async (IIstruttoriaDbContextFactory dbFactory, CancellationToken ct) =>
        {
            try
            {
                await using var db = await dbFactory.CreateDbContextAsync(ct);
                // CanConnectAsync basta: non serve interrogare dati, solo che il database risponda.
                var pronto = await db.Database.CanConnectAsync(ct);
                return pronto ? Results.Ok(new { stato = "pronto" }) : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
            catch
            {
                // Mai il dettaglio dell'eccezione nella risposta (§3.6: "senza dettagli sensibili") —
                // una stringa di connessione o un percorso interno non deve mai raggiungere un client
                // non autenticato.
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        })
        .AllowAnonymous()
        .WithName("SalutePronto");
    }
}
