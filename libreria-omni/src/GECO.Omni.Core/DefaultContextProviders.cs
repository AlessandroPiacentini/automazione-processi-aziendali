using GECO.Omni.Abstractions;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Core;

/// <summary>Provider di contesto no-op: restituisce null per tutti i campi.</summary>
internal sealed class DefaultAgenticContextProvider : IAgenticContextProvider { }

/// <summary>Provider legacy che espone solo la API key tramite un delegate.</summary>
internal sealed class LegacyApiKeyContextProvider(Func<string> getApiKey) : IAgenticContextProvider
{
    public string? GetApiKey() => getApiKey();
}

/// <summary>
/// Strategia di esecuzione tool auto-approving: adatta a scenari server-side dove il consenso sta altrove
/// (<c>IActionGuard</c> per le azioni irreversibili, allowlist per tool). È il <b>default</b> del Core, non una scelta
/// dell'host: la prima volta che viene usata in un processo scrive un avviso, così un host che si è dimenticato di
/// registrare la propria strategia lo vede nei log invece di scoprirlo in produzione.
/// </summary>
public sealed class AutoApproveToolExecutionStrategy(Microsoft.Extensions.Logging.ILogger<AutoApproveToolExecutionStrategy>? logger = null) : IToolExecutionStrategy
{
    private static int _avvisato;

    public Task<ToolApprovalDecision> RequestApprovalAsync(string toolName, string argumentsJson, CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _avvisato, 1) == 0)
            logger?.LogWarning("Nessuna IToolExecutionStrategy registrata dall'host: i tool vengono approvati automaticamente (primo tool: {Tool}). " +
                               "Registrare una strategia con consenso se il processo espone azioni che richiedono una persona.", toolName);
        return Task.FromResult(ToolApprovalDecision.Approved);
    }
}
