namespace GECO.Omni.Core;

/// <summary>
/// Accesso scoped alla lista di Vector Store disponibili per la run agent corrente.
/// L'orchestratore la popola all'inizio di ogni <c>RunStreamingAsync</c>;
/// i tool la leggono da qui senza conoscere la sorgente (tenant, user, config…).
/// </summary>
public interface IVectorStoreContextAccessor
{
    IReadOnlyList<VectorStoreDescriptor> Current { get; }

    /// <summary>Sostituisce la lista corrente. Chiamato dall'orchestratore ad inizio run.</summary>
    void Set(IReadOnlyList<VectorStoreDescriptor> descriptors);

    /// <summary>Azzera la lista. Chiamato dall'orchestratore alla fine della run.</summary>
    void Clear();
}
