using Microsoft.AspNetCore.Identity;

namespace GECO.Omni.Cqs.Server.Sicurezza;

/// <summary>
/// Wrapper su <see cref="PasswordHasher{TUser}"/> (PBKDF2, la stessa implementazione di ASP.NET Core
/// Identity) per gli utenti POC (ADR-09: "utenti nominativi definiti in configurazione, password con
/// hash") — nessuna dipendenza aggiuntiva: <c>Microsoft.Extensions.Identity.Core</c> basta per l'hasher
/// da solo, senza il resto del sistema Identity (store, cookie, ecc.) che qui non serve.
/// </summary>
public static class PasswordHasherPoc
{
    private static readonly PasswordHasher<string> Hasher = new();

    /// <summary>Calcola l'hash da mettere in configurazione (<c>UtentePocoOptions.HashPassword</c>) — usato per generare la configurazione, mai a runtime sulla password in chiaro dell'utente che ha già un hash.</summary>
    public static string CalcolaHash(string password) => Hasher.HashPassword(user: "", password);

    /// <summary>Verifica la password in chiaro fornita al login contro l'hash configurato.</summary>
    public static bool Verifica(string hash, string password) =>
        Hasher.VerifyHashedPassword(user: "", hash, password) is PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded;
}
