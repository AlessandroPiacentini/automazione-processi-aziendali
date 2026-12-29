using GECO.Omni.Cqs.Server.Errori;
using GECO.Omni.Istruttoria.Core.Definizioni;
using Microsoft.AspNetCore.Authorization;

namespace GECO.Omni.Cqs.Server.Definizioni;

internal sealed record ConfigurazioneDto(string Prodotto, string Versione, string ProviderModello, IReadOnlyList<string> DefinizioniDisponibili);
internal sealed record DefinizioneSommarioDto(string Id, IReadOnlyList<string> Varianti);
internal sealed record ErroreValidazioneDto(int Riga, int Colonna, string Messaggio, string Regola);
internal sealed record RisultatoValidazioneDto(bool Valida, IReadOnlyList<ErroreValidazioneDto> Errori);

public static class DefinizioniEndpoints
{
    public static void MappaDefinizioniEndpoints(this IEndpointRouteBuilder app)
    {
        var gruppo = app.MapGroup("/api/v1").RequireAuthorization();

        gruppo.MapGet("/configurazione", (FileSystemDefinizioneStore store, Microsoft.Extensions.Options.IOptions<ServerOptions> opzioni) =>
            Results.Ok(new ConfigurazioneDto("GECO.Omni Istruttoria CQS", "v0.1", opzioni.Value.Llm.Provider, [])))
            .WithName("Configurazione");

        gruppo.MapGet("/definizioni", async (FileSystemDefinizioneStore store, CancellationToken ct) =>
        {
            var id = await store.ElencaIdAsync(ct);
            var risultato = new List<DefinizioneSommarioDto>();
            foreach (var defId in id)
            {
                var def = await store.OttieniAsync(defId, ct);
                if (def is not null)
                    risultato.Add(new DefinizioneSommarioDto(def.Id, def.Varianti.Select(v => v.Id).ToList()));
            }
            return Results.Ok(risultato);
        })
        .WithName("ElencaDefinizioni");

        gruppo.MapGet("/definizioni/{id}", async (string id, FileSystemDefinizioneStore store, CancellationToken ct) =>
        {
            var def = await store.OttieniAsync(id, ct);
            return def is null
                ? ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.DefinizioneNonTrovata, $"Definizione '{id}' non trovata.")
                : Results.Ok(def);
        })
        .WithName("OttieniDefinizione");

        gruppo.MapPost("/definizioni/valida", async (string id, FileSystemDefinizioneStore store, CancellationToken ct) =>
        {
            var risultato = await store.ValidaAsync(id, ct);
            if (risultato is null)
                return ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.DefinizioneNonTrovata, $"Definizione '{id}' non trovata.");

            var dto = new RisultatoValidazioneDto(
                risultato.Valida,
                risultato.Errori.Select(e => new ErroreValidazioneDto(e.Riga, e.Colonna, e.Messaggio, e.Regola)).ToList());
            return Results.Ok(dto);
        })
        .RequireAuthorization(p => p.RequireRole(Sicurezza.RuoloValori.AmministratoreDefinizioni))
        .WithName("ValidaDefinizione");
    }
}
