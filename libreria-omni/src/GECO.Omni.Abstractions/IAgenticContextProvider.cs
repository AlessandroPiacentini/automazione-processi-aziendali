namespace GECO.Omni.Abstractions;

/// <summary>
/// Servizio scoped che fornisce il contesto per-tenant/per-utente al sistema agentico.
/// L'applicazione host implementa questa interfaccia per fornire chiavi API, override di modello
/// e informazioni sull'identità utente risolte dal proprio storage (DB, sessione, ecc.).
/// </summary>
public interface IAgenticContextProvider
{
    /// <summary>
    /// Restituisce la chiave API del provider AI per lo scope corrente (es. tenant).
    /// Null = usa la chiave da configurazione globale.
    /// </summary>
    string? GetApiKey() => null;

    /// <summary>
    /// Restituisce l'override del modello predefinito per lo scope corrente.
    /// Null = usa il modello dalla configurazione globale.
    /// </summary>
    string? GetDefaultModel() => null;

    /// <summary>
    /// Restituisce il contesto utente per lo scope corrente.
    /// Null = nessun contesto utente disponibile (scenario anonimo o non interattivo).
    /// </summary>
    Task<AgenticUserContext?> GetUserContextAsync() => Task.FromResult<AgenticUserContext?>(null);
}

/// <summary>
/// POCO neutro che descrive l'utente corrente. Usato per arricchire il prompt di sistema
/// e il tracking degli utilizzi. L'host popola questo da il proprio identity store.
/// </summary>
public class AgenticUserContext
{
    public string? DisplayName { get; set; }
    public string? Email { get; set; }
    public string? Role { get; set; }
    public string? TenantName { get; set; }

    /// <summary>
    /// Identificatore univoco del tenant per la security enforcement nei tool.
    /// Quando valorizzato, tutti i tool che accedono a dati persistenti devono forzare
    /// questo valore nelle query — il LLM non deve mai controllare il tenant scoping.
    /// </summary>
    public string? TenantId { get; set; }

    /// <summary>Claim arbitrari extra che l'host vuole esporre nel system prompt.</summary>
    public Dictionary<string, string> CustomClaims { get; set; } = new();
}
