using System.Text.RegularExpressions;
using GECO.Corso.Infrastructure.Services;
using GECO.Corso.Web.Services;

namespace GECO.Corso.Web.Security;

/// <summary>
/// Conta le pagine viste: le pagine dello studente (per chi è entrato) e la vetrina (anonimo, solo un contatore).
/// Solo risposte 200 a richieste GET; i programmi automatici non si contano.
/// </summary>
public partial class AnalisiMiddleware(RequestDelegate next, AnalisiRegistro registro)
{
    [GeneratedRegex("bot|crawl|spider|slurp|preview|monitor|curl|wget|python|headless|uptime|facebookexternalhit", RegexOptions.IgnoreCase)]
    private static partial Regex Automatico();

    public async Task InvokeAsync(HttpContext ctx)
    {
        await next(ctx);
        try
        {
            if (!HttpMethods.IsGet(ctx.Request.Method) || ctx.Response.StatusCode != StatusCodes.Status200OK) return;
            var p = (ctx.Request.Path.Value ?? "/").TrimEnd('/');
            if (p.Length == 0) p = "/";
            if (Automatico().IsMatch(ctx.Request.Headers.UserAgent.ToString())) return;

            if (p.Equals("/acquista", StringComparison.OrdinalIgnoreCase)) { await registro.ContaAsync("vetrina:visita"); return; }
            if (ctx.User.Identity?.IsAuthenticated != true || LessonAccessService.UserId(ctx.User) is not { } id) return;
            if (p == "/" || p == "/piano" || p == "/profilo" || p.StartsWith("/modulo/", StringComparison.OrdinalIgnoreCase) || p.StartsWith("/lezione/", StringComparison.OrdinalIgnoreCase))
                await registro.PaginaVistaAsync(id, p);
        }
        catch { /* le statistiche non devono mai rompere una pagina */ }
    }
}

public static class AnalisiMiddlewareExtensions
{
    public static IApplicationBuilder UseCorsoAnalisi(this IApplicationBuilder app) => app.UseMiddleware<AnalisiMiddleware>();
}
