using GECO.Omni.Abstractions;

namespace GECO.Omni.Cqs.Tools.Tests.Fakes;

/// <summary>Fake di <see cref="IAgenticContextProvider"/>: restituisce sempre lo stesso <see cref="AgenticUserContext"/> di test, indipendentemente da qualsiasi argomento tool.</summary>
internal sealed class FakeAgenticContextProvider(string tenantId) : IAgenticContextProvider
{
    public int ChiamateGetUserContext { get; private set; }

    public Task<AgenticUserContext?> GetUserContextAsync()
    {
        ChiamateGetUserContext++;
        return Task.FromResult<AgenticUserContext?>(new AgenticUserContext { TenantId = tenantId });
    }
}
