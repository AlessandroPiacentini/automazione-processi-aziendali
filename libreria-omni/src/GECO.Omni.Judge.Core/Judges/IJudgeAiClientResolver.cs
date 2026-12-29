using GECO.Omni.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Omni.Judge.Core.Judges;

/// <summary>
/// Risolve a runtime l'<see cref="IAiResponsesClient"/> registrato sotto una data chiave provider.
/// Riuso concettuale di <c>IAiResponsesClientResolver</c> (GECO.Omni.Core) — implementazione
/// propria per non introdurre una dipendenza da GECO.Omni.Core in Judge.Core (design §4.1).
/// </summary>
internal interface IJudgeAiClientResolver
{
    /// <summary>Restituisce il client registrato sotto <paramref name="providerKey"/>. Lancia se non registrato.</summary>
    IAiResponsesClient GetClient(string providerKey);
}

internal sealed class JudgeAiClientResolver(IServiceProvider serviceProvider) : IJudgeAiClientResolver
{
    public IAiResponsesClient GetClient(string providerKey) =>
        serviceProvider.GetRequiredKeyedService<IAiResponsesClient>(providerKey);
}
