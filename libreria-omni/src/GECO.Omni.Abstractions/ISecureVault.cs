namespace GECO.Omni.Abstractions;

/// <summary>
/// Vault per la gestione sicura dei segreti dell'applicazione (chiavi API, token OAuth, credenziali).
/// Le implementazioni concrete scelgono la strategia di cifratura appropriata all'ambiente:
/// Windows DPAPI per desktop monoutente, Azure Key Vault o AWS Secrets Manager per server,
/// in-memory per testing.
/// </summary>
public interface ISecureVault
{
    /// <summary>Recupera e decifra il segreto associato alla chiave. Restituisce <c>null</c> se non esiste.</summary>
    Task<string?> GetAsync(string key);

    /// <summary>Salva o sovrascrive il segreto associato alla chiave, cifrandolo prima della persistenza.</summary>
    Task SetAsync(string key, string value);

    /// <summary>Elimina definitivamente il segreto. Nessuna eccezione se non esiste.</summary>
    Task DeleteAsync(string key);
}
