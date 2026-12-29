namespace GECO.CRM.Web.Endpoints;

/// <summary>
/// Protected Resource Metadata (RFC 9728) per l'endpoint /mcp — permette a client OAuth-aware come
/// Claude/Cowork di scoprire automaticamente quale authorization server (GECO.Auth) usare per
/// ottenere un token valido, invece di tentare una Dynamic Client Registration contro GECO.CRM
/// stesso (che non è un authorization server e non la supporta).
/// </summary>
public static class OAuthMetadataEndpoints
{
    public static IEndpointRouteBuilder MapOAuthMetadataEndpoints(this IEndpointRouteBuilder app, IConfiguration configuration)
    {
        var authority = configuration["GecoAuth:Authority"] ?? "https://auth.example.com";

        app.MapGet("/.well-known/oauth-protected-resource", (HttpRequest request) =>
        {
            var resource = $"{request.Scheme}://{request.Host}/mcp";
            return Results.Ok(new
            {
                resource,
                authorization_servers = new[] { authority },
                scopes_supported = new[] { "openid", "profile", "email", "geco.app.access" },
                bearer_methods_supported = new[] { "header" }
            });
        })
        .WithName("OAuthProtectedResourceMetadata")
        .WithTags("OAuth")
        .AllowAnonymous();

        return app;
    }
}
