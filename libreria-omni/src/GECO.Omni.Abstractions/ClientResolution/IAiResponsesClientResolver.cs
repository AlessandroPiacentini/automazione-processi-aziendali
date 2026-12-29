using GECO.Omni.Abstractions;

namespace GECO.Omni.Core;

/// <summary>
/// Resolver runtime che restituisce l'implementazione <see cref="IAiResponsesClient"/>
/// registrata sotto una data chiave provider (es. "openai", "anthropic", "gemini").
/// I provider adapter si registrano via <c>AddKeyedScoped&lt;IAiResponsesClient, ...&gt;(key)</c>
/// nelle proprie estensioni <c>Add&lt;Provider&gt;Provider()</c>.
/// </summary>
public interface IAiResponsesClientResolver
{
    /// <summary>Restituisce il client per la chiave provider indicata. Lancia se non registrato.</summary>
    IAiResponsesClient GetClient(string providerKey);

    /// <summary>Restituisce true se un client è registrato sotto la chiave indicata.</summary>
    bool IsRegistered(string providerKey);
}
