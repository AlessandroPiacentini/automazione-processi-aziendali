namespace GECO.Omni.Core;

/// <summary>
/// Descrittore di un Vector Store disponibile in una run agent.
/// Il <see cref="Name"/> è la chiave semantica che il modello usa nei tool call;
/// il <see cref="VectorStoreId"/> è l'identificativo tecnico del provider.
/// </summary>
public sealed record VectorStoreDescriptor(
    string Name,
    string VectorStoreId,
    string Description);
