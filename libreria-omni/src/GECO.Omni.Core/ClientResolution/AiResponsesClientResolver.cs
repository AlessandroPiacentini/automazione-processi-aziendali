using GECO.Omni.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Omni.Core;

internal sealed class AiResponsesClientResolver : IAiResponsesClientResolver
{
    private readonly IServiceProvider _sp;

    public AiResponsesClientResolver(IServiceProvider sp) => _sp = sp;

    public IAiResponsesClient GetClient(string providerKey) =>
        _sp.GetRequiredKeyedService<IAiResponsesClient>(providerKey);

    public bool IsRegistered(string providerKey) =>
        _sp.GetKeyedService<IAiResponsesClient>(providerKey) is not null;
}
