using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace GECO.Omni.Cqs.Server.Sicurezza;

/// <summary>Nomi dei claim non standard usati da questo host — <see cref="TenantId"/> è quello letto da <see cref="HttpClaimsAgenticContextProvider"/> e da ogni endpoint (ADR-09: mai dal corpo della richiesta).</summary>
public static class ClaimNonStandard
{
    public const string TenantId = "tenant_id";
}

/// <summary>Emette un JWT firmato (HMAC-SHA256) al login riuscito — ADR-09: "POC: utenti nominativi ... stessa pipeline di claims" (della produzione OIDC, che questo token imita nella forma, non nel meccanismo di firma).</summary>
public sealed class EmettitoreToken(IOptions<OpzioniAutenticazione> opzioni)
{
    public string Emetti(UtentePocoOptions utente)
    {
        var opz = opzioni.Value;
        if (string.IsNullOrWhiteSpace(opz.ChiaveFirmaJwt))
            throw new InvalidOperationException("ChiaveFirmaJwt non configurata — l'emissione di token è fail-closed, nessuna chiave implicita.");

        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, utente.NomeUtente),
            new(ClaimTypes.Role, utente.Ruolo),
            new(ClaimNonStandard.TenantId, utente.TenantId),
        };
        if (utente.NomeVisualizzato is { Length: > 0 } nome)
            claims.Add(new Claim("nome_visualizzato", nome));

        var chiave = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(opz.ChiaveFirmaJwt));
        var credenziali = new SigningCredentials(chiave, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: opz.Issuer,
            audience: opz.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(opz.DurataTokenMinuti),
            signingCredentials: credenziali);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
