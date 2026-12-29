using System.Security.Claims;
using GECO.Omni.Abstractions;
using Microsoft.AspNetCore.Http;

namespace GECO.Omni.Cqs.Server.Sicurezza;

/// <summary>
/// ADR-09 (nominata esplicitamente): "il tenant e l'utente si ricavano SOLO dal principal autenticato
/// (claims), tramite un <c>HttpClaimsAgenticContextProvider</c> scoped; mai da parametri della
/// richiesta o dal modello." Legge <see cref="ClaimNonStandard.TenantId"/>/<see cref="ClaimTypes.Role"/>
/// dal <see cref="ClaimsPrincipal"/> della richiesta corrente — nessuna risoluzione alternativa, nessun
/// fallback su un tenant fisso (a differenza della demo, che ha un solo tenant hardcoded per l'intero
/// processo: qui ogni richiesta ha il proprio principal).
/// </summary>
public sealed class HttpClaimsAgenticContextProvider(IHttpContextAccessor httpContextAccessor) : IAgenticContextProvider
{
    public Task<AgenticUserContext?> GetUserContextAsync()
    {
        var user = httpContextAccessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
            return Task.FromResult<AgenticUserContext?>(null);

        var contesto = new AgenticUserContext
        {
            DisplayName = user.FindFirstValue("nome_visualizzato") ?? user.FindFirstValue(ClaimTypes.Name),
            Role = user.FindFirstValue(ClaimTypes.Role),
            TenantId = user.FindFirstValue(ClaimNonStandard.TenantId)
                ?? throw new InvalidOperationException("Principal autenticato senza claim tenant_id — un token valido deve sempre averlo (EmettitoreToken/ApiKeyAuthenticationHandler lo aggiungono sempre)."),
        };
        return Task.FromResult<AgenticUserContext?>(contesto);
    }
}

/// <summary>Estensioni per leggere tenant/ruolo dal principal nel codice degli endpoint — stessa fonte di <see cref="HttpClaimsAgenticContextProvider"/>, senza passare per l'interfaccia generica quando basta il dato grezzo.</summary>
public static class ClaimsPrincipalEstensioni
{
    public static string TenantIdRichiesto(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(ClaimNonStandard.TenantId)
        ?? throw new InvalidOperationException("Principal autenticato senza claim tenant_id.");

    public static bool HaRuolo(this ClaimsPrincipal principal, string ruolo) => principal.IsInRole(ruolo);
}
