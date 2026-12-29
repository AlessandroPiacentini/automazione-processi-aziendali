using System.Text.Json;

namespace GECO.Omni.Cqs.Server.Errori;

/// <summary>
/// ADR-09/05-api-integrazione.md §2: "il tenant deriva sempre dal principal; un eventuale
/// <c>tenant_id</c> nel corpo è rifiutato." Controllo strutturale sul JSON (non una ricerca testuale
/// nel corpo grezzo, che colpirebbe anche una stringa che contiene casualmente quella sequenza) — solo
/// sulle proprietà di primo livello, prima che il model binder costruisca il DTO.
/// </summary>
public sealed class TenantIdCorpoMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (HaContenutoJson(context.Request) && await CorpoDichiaraTenantIdAsync(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(new
            {
                type = "about:blank",
                title = "Richiesta non valida",
                status = 400,
                detail = "Il tenant deriva sempre dal principal autenticato — 'tenant_id' non è ammesso nel corpo della richiesta.",
                codice = CodiceErrore.TenantIdNelCorpo,
            });
            return;
        }

        await next(context);
    }

    private static bool HaContenutoJson(HttpRequest request) =>
        (request.Method is "POST" or "PUT" or "PATCH") &&
        request.ContentType?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true;

    private static async Task<bool> CorpoDichiaraTenantIdAsync(HttpRequest request)
    {
        request.EnableBuffering();
        try
        {
            using var documento = await JsonDocument.ParseAsync(request.Body, default, request.HttpContext.RequestAborted);
            return documento.RootElement.ValueKind == JsonValueKind.Object &&
                   (documento.RootElement.TryGetProperty("tenant_id", out _) || documento.RootElement.TryGetProperty("tenantId", out _));
        }
        catch (JsonException)
        {
            // Corpo non-JSON valido: non è compito di questo middleware segnalarlo — il model binder a
            // valle lo farà con il proprio 400 specifico.
            return false;
        }
        finally
        {
            request.Body.Position = 0;
        }
    }
}
