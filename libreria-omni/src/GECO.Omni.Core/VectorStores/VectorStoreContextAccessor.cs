namespace GECO.Omni.Core;

/// <summary>
/// Implementazione scoped — una istanza per scope DI (richiesta HTTP / circuito Blazor).
/// Non usa AsyncLocal: la propagazione ExecutionContext non è affidabile attraverso Task.WhenAll.
/// </summary>
internal sealed class VectorStoreContextAccessor : IVectorStoreContextAccessor
{
    private IReadOnlyList<VectorStoreDescriptor> _current = [];

    public IReadOnlyList<VectorStoreDescriptor> Current => _current;

    public void Set(IReadOnlyList<VectorStoreDescriptor> descriptors) =>
        _current = descriptors ?? [];

    public void Clear() => _current = [];
}
