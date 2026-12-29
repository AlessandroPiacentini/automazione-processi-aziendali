using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Cqs.Server.Sicurezza;

/// <summary>Nome dello schema di autenticazione per <c>X-Api-Key</c> (docs/architettura/api-integrazione.md §2) — i sistemi esterni, mai un utente nominativo.</summary>
public static class SchemaApiKey
{
    public const string Nome = "ApiKey";
    public const string NomeIntestazione = "X-Api-Key";
}

public sealed class ApiKeyAuthenticationSchemeOptions : AuthenticationSchemeOptions;

/// <summary>Autentica una richiesta con l'intestazione <c>X-Api-Key</c> contro le chiavi configurate (<see cref="OpzioniAutenticazione.ChiaviApi"/>) — ruolo sempre <c>sistema</c> (§4), tenant dalla chiave, mai dalla richiesta.</summary>
public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<ApiKeyAuthenticationSchemeOptions> options,
    IOptions<OpzioniAutenticazione> opzioniAutenticazione,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<ApiKeyAuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(SchemaApiKey.NomeIntestazione, out var valori) || valori.Count == 0)
            return Task.FromResult(AuthenticateResult.NoResult());

        var chiaveFornita = valori[0];
        var chiaveConfigurata = opzioniAutenticazione.Value.ChiaviApi.FirstOrDefault(c => c.Chiave == chiaveFornita);
        if (chiaveConfigurata is null)
            return Task.FromResult(AuthenticateResult.Fail("Chiave API non riconosciuta."));

        var claims = new List<Claim>
        {
            new(ClaimTypes.Role, RuoloValori.Sistema),
            new(ClaimNonStandard.TenantId, chiaveConfigurata.TenantId),
            new(ClaimTypes.Name, chiaveConfigurata.Nome ?? "sistema"),
        };
        var identity = new ClaimsIdentity(claims, SchemaApiKey.Nome);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, SchemaApiKey.Nome);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
