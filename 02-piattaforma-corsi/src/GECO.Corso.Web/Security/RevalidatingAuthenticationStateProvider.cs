using System.Security.Claims;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace GECO.Corso.Web.Security;

/// <summary>
/// Per le pagine admin (circuito interattivo): ogni minuto ricontrolla security stamp e stato.
/// Una sospensione o un cambio password chiude anche il circuito, non solo i prossimi caricamenti.
/// </summary>
public class RevalidatingAuthenticationStateProvider(
    ILoggerFactory loggerFactory,
    IServiceScopeFactory scopeFactory,
    IOptions<IdentityOptions> options)
    : RevalidatingServerAuthenticationStateProvider(loggerFactory)
{
    protected override TimeSpan RevalidationInterval => TimeSpan.FromMinutes(1);

    protected override async Task<bool> ValidateAuthenticationStateAsync(AuthenticationState state, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<Studente>>();
        var user = await users.GetUserAsync(state.User);
        if (user is null || user.Stato != StatoStudente.Attivo) return false;
        if (!users.SupportsUserSecurityStamp) return true;

        var claim = options.Value.ClaimsIdentity.SecurityStampClaimType;
        var principalStamp = state.User.FindFirstValue(claim);
        var userStamp = await users.GetSecurityStampAsync(user);
        return principalStamp == userStamp;
    }
}
