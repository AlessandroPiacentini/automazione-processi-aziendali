namespace GECO.Corso.Web.Security;

public static class SecurityHeaders
{
    // CSP: niente script inline né CDN. hls.js gira in un worker da blob:, il video usa MediaSource (blob:).
    private const string Csp =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
        "media-src 'self' blob:; worker-src 'self' blob:; connect-src 'self' ws: wss:; " +
        "frame-ancestors 'none'; base-uri 'self'; form-action 'self'";

    public static IApplicationBuilder UseCorsoSecurityHeaders(this IApplicationBuilder app)
        => app.Use(async (ctx, next) =>
        {
            var h = ctx.Response.Headers;
            h["X-Content-Type-Options"] = "nosniff";
            h["X-Frame-Options"] = "DENY";
            h["Referrer-Policy"] = IsTokenPage(ctx.Request.Path) ? "no-referrer" : "same-origin";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            h["Content-Security-Policy"] = Csp;
            await next();
        });

    // Le pagine con token nella query non devono finire in nessun Referer.
    private static bool IsTokenPage(PathString p)
        => p.StartsWithSegments("/invito") || p.StartsWithSegments("/reimposta-password");

    /// <summary>Percorsi che non sono pagine: niente redirect al login né re-execute su /not-found.</summary>
    public static bool IsNonPage(PathString p)
        => p.StartsWithSegments("/video") || p.StartsWithSegments("/allegati") || p.StartsWithSegments("/poster") || p.StartsWithSegments("/copertina") || p.StartsWithSegments("/admin/api")
           || p.StartsWithSegments("/api") || p.StartsWithSegments("/health") || p.StartsWithSegments("/stripe");
}
