using System.Security.Claims;
using GECO.Omni.Cqs.Server.Errori;
using GECO.Omni.Cqs.Server.Esportazione;
using GECO.Omni.Cqs.Server.Registro;
using GECO.Omni.Cqs.Server.Sicurezza;
using GECO.Omni.Istruttoria;

namespace GECO.Omni.Cqs.Server.Pratiche;

public static class PraticheEndpoints
{
    public static void MappaPraticheEndpoints(this IEndpointRouteBuilder app)
    {
        var gruppo = app.MapGroup("/api/v1/pratiche").RequireAuthorization();

        gruppo.MapPost("/", async (CreaPraticaRequest richiesta, ClaimsPrincipal principal, PraticaRepository repo, IdempotencyStoreInMemoria idem, HttpRequest http) =>
        {
            var tenantId = principal.TenantIdRichiesto();
            return await Idempotenza.EseguiAsync(http, idem, tenantId, richiesta, async () =>
            {
                var pratica = await repo.CreaAsync(tenantId, richiesta, principal.Identity?.Name ?? "sconosciuto", http.HttpContext!.RequestAborted);
                return Results.Created($"/api/v1/pratiche/{pratica.Id}", pratica);
            });
        })
        .RequireAuthorization(p => p.RequireRole(RuoloValori.Istruttore, RuoloValori.Sistema))
        .WithName("CreaPratica");

        gruppo.MapGet("/", async (string? stato, DateOnly? dal, DateOnly? al, string? riferimento_esterno, int? limite, string? cursore, string? formato, ClaimsPrincipal principal, PraticaRepository repo, CancellationToken ct) =>
        {
            var tenantId = principal.TenantIdRichiesto();
            var lim = Math.Clamp(limite ?? 50, 1, 200);
            var scarto = int.TryParse(cursore, out var s) ? s : 0;
            var (pratiche, successivo) = await repo.ElencaAsync(tenantId, stato, dal, al, riferimento_esterno, lim, scarto, ct);

            // F3.6: "esportazione CSV per elenchi di pratiche" (docs/architettura/api-integrazione.md §7) — stessi
            // filtri/paginazione della forma JSON, nessun dump illimitato separato: chi vuole di più
            // pagina con `cursore` come già fa per il JSON.
            if (string.Equals(formato, "csv", StringComparison.OrdinalIgnoreCase))
                return Results.Text(EsportazioneCsv.Pratiche(pratiche), "text/csv", System.Text.Encoding.UTF8);

            return Results.Ok(new { pratiche, successivo });
        })
        .RequireAuthorization(p => p.RequireRole(RuoloValori.Istruttore, RuoloValori.Approvatore, RuoloValori.Revisore, RuoloValori.Sistema))
        .WithName("ElencaPratiche");

        gruppo.MapGet("/{id}", async (string id, ClaimsPrincipal principal, PraticaRepository repo, CancellationToken ct) =>
        {
            var pratica = await repo.OttieniAsync(principal.TenantIdRichiesto(), id, ct);
            return pratica is null
                ? ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.PraticaNonTrovata, $"Pratica '{id}' non trovata.")
                : Results.Ok(pratica);
        })
        .WithName("OttieniPratica");

        gruppo.MapPatch("/{id}", async (string id, AggiornaPraticaRequest richiesta, ClaimsPrincipal principal, PraticaRepository repo, CancellationToken ct) =>
        {
            var tenantId = principal.TenantIdRichiesto();
            var esistente = await repo.OttieniAsync(tenantId, id, ct);
            if (esistente is null)
                return ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.PraticaNonTrovata, $"Pratica '{id}' non trovata.");

            var aggiornata = await repo.AggiornaAsync(tenantId, id, richiesta, ct);
            return aggiornata is null
                ? ProblemaHttp.Risultato(StatusCodes.Status409Conflict, CodiceErrore.PraticaNonModificabile, $"Pratica '{id}' non è modificabile nello stato '{esistente.Stato}'.")
                : Results.Ok(aggiornata);
        })
        .RequireAuthorization(p => p.RequireRole(RuoloValori.Istruttore))
        .WithName("AggiornaPratica");

        gruppo.MapDelete("/{id}", async (string id, ClaimsPrincipal principal, PraticaRepository repo, RegistroPraticaTrail registro, CancellationToken ct) =>
        {
            var eliminata = await repo.CancellaAsync(principal.TenantIdRichiesto(), id, ct);
            if (!eliminata)
                return ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.PraticaNonTrovata, $"Pratica '{id}' non trovata.");

            // ADR-06: voce di registro per la cancellazione.
            await registro.RegistraCancellazioneAsync(id, principal.Identity?.Name ?? "sconosciuto", ct);
            return Results.NoContent();
        })
        .RequireAuthorization(p => p.RequireRole(RuoloValori.Amministratore))
        .WithName("CancellaPratica");

        gruppo.MapPost("/{id}/documenti", async (string id, HttpRequest richiesta, ClaimsPrincipal principal, PraticaRepository repo, IArchivioDocumenti archivio, IdempotencyStoreInMemoria idem, CancellationToken ct) =>
        {
            var tenantId = principal.TenantIdRichiesto();
            if (!richiesta.HasFormContentType)
                return ProblemaHttp.Risultato(StatusCodes.Status400BadRequest, CodiceErrore.CorpoNonValido, "Corpo multipart/form-data atteso.");

            var form = await richiesta.ReadFormAsync(ct);
            var file = form.Files["file"];
            var tipoDocumento = form["tipo_documento"].ToString();
            if (file is null || string.IsNullOrWhiteSpace(tipoDocumento))
            {
                return ProblemaHttp.Risultato(StatusCodes.Status400BadRequest, CodiceErrore.CorpoNonValido,
                    "Campi 'file' e 'tipo_documento' obbligatori (nessun classificatore automatico collegato).");
            }

            return await Idempotenza.EseguiAsync(richiesta, idem, tenantId, new { id, file.FileName, tipoDocumento }, async () =>
            {
                var formato = Path.GetExtension(file.FileName).TrimStart('.').ToLowerInvariant();

                // F3.6: esito-pratica.v1.schema.json richiede documenti[].sha256 — calcolato una volta
                // qui, sul contenuto caricato, mai ricalcolato altrove (stesso file finisce sia in
                // archivio sia, come hash, nell'esportazione).
                string sha256;
                using (var buffer = new MemoryStream())
                {
                    await using var origine = file.OpenReadStream();
                    await origine.CopyToAsync(buffer, ct);
                    sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(buffer.ToArray()));
                }

                var documento = await repo.AggiungiDocumentoAsync(tenantId, id, tipoDocumento, file.FileName, formato, sha256, principal.Identity?.Name ?? "sconosciuto", ct);
                if (documento is null)
                    return ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.PraticaNonTrovata, $"Pratica '{id}' non trovata.");

                await using var contenuto = file.OpenReadStream();
                await archivio.ScriviAsync(tenantId, id, documento.Id, contenuto, ct);

                return Results.Created($"/api/v1/pratiche/{id}/documenti/{documento.Id}",
                    new RispostaCaricamentoDocumento(documento.Id, documento.TipoDocumentoId, Confidenza: null, Metodo: "confermato-utente"));
            });
        })
        .RequireAuthorization(p => p.RequireRole(RuoloValori.Istruttore, RuoloValori.Sistema))
        .DisableAntiforgery()
        .WithName("CaricaDocumento");

        gruppo.MapGet("/{id}/documenti/{doc}/contenuto", async (string id, string doc, ClaimsPrincipal principal, PraticaRepository repo, IArchivioDocumenti archivio, CancellationToken ct) =>
        {
            var tenantId = principal.TenantIdRichiesto();
            var documento = await repo.OttieniDocumentoAsync(tenantId, id, doc, ct);
            if (documento is null)
                return ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.DocumentoNonTrovato, $"Documento '{doc}' non trovato.");

            var contenuto = await archivio.LeggiAsync(tenantId, id, doc, ct);
            if (contenuto is null)
                return ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.DocumentoNonTrovato, "Contenuto non presente in archivio.");

            return Results.File(contenuto, "application/octet-stream", documento.NomeFile);
        })
        .WithName("ContenutoDocumento");

        gruppo.MapDelete("/{id}/documenti/{doc}", async (string id, string doc, ClaimsPrincipal principal, PraticaRepository repo, IArchivioDocumenti archivio, CancellationToken ct) =>
        {
            var tenantId = principal.TenantIdRichiesto();
            var rimosso = await repo.RimuoviDocumentoAsync(tenantId, id, doc, ct);
            if (!rimosso)
                return ProblemaHttp.Risultato(StatusCodes.Status404NotFound, CodiceErrore.DocumentoNonTrovato, $"Documento '{doc}' non trovato o pratica non in bozza.");
            await archivio.EliminaAsync(tenantId, id, doc, ct);
            return Results.NoContent();
        })
        .RequireAuthorization(p => p.RequireRole(RuoloValori.Istruttore))
        .WithName("RimuoviDocumento");
    }
}
