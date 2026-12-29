using System.Security.Cryptography;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using OpenIddict.Validation.AspNetCore;

namespace GECO.CRM.Web.Mcp;

/// <summary>
/// Auth dedicata all'endpoint MCP, con due percorsi accettati sotto un solo scheme registrato sulla
/// policy (vedi Program.cs — <c>/mcp</c> elenca solo <see cref="SchemeName"/>, non anche lo scheme
/// OpenIddictValidation): token bearer statico da <c>CRM_MCP_TOKEN</c> per usi automatizzati, oppure
/// — se il token non combacia — un vero token OAuth emesso da GECO.Auth per il client
/// "claude-cowork", delegato internamente allo scheme OpenIddictValidation. La delega è avvolta in
/// try/catch: se GECO.Auth non è raggiungibile (locale/test, o un'interruzione transitoria in
/// produzione) il risultato è "non autenticato" (401), non un errore del server (500) — un fallimento
/// dell'infrastruttura OAuth non deve rompere le richieste che usano il token statico, il cui esito è
/// già deciso prima che questo percorso venga anche solo raggiunto.
/// </summary>
public class McpBearerAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IConfiguration configuration)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "McpBearer";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("Authorization", out var authHeader))
        {
            return AuthenticateResult.NoResult();
        }

        var value = authHeader.ToString();
        if (!value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var token = value["Bearer ".Length..].Trim();

        var expectedToken = configuration["CRM_MCP_TOKEN"];
        if (!string.IsNullOrEmpty(expectedToken) && TokensMatch(token, expectedToken))
        {
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "mcp-client")], SchemeName);
            return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
        }

        try
        {
            var oauthResult = await Context.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
            if (oauthResult.Succeeded)
            {
                return oauthResult;
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Validazione OAuth del token /mcp fallita (GECO.Auth irraggiungibile o non configurato).");
        }

        return AuthenticateResult.Fail("Token non valido.");
    }

    private static bool TokensMatch(string provided, string expected)
    {
        var providedBytes = Encoding.UTF8.GetBytes(provided);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        return providedBytes.Length == expectedBytes.Length && CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
    }

    /// <summary>
    /// Puntatore ai Protected Resource Metadata (RFC 9728) sul 401 — client OAuth-aware come
    /// Claude/Cowork lo leggono per scoprire l'authorization server (GECO.Auth) invece di tentare una
    /// Dynamic Client Registration contro questo stesso endpoint, che non la supporta.
    /// </summary>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        var resourceMetadataUrl = $"{Request.Scheme}://{Request.Host}/.well-known/oauth-protected-resource";
        Response.Headers.Append("WWW-Authenticate", $"Bearer resource_metadata=\"{resourceMetadataUrl}\"");
        return base.HandleChallengeAsync(properties);
    }
}
