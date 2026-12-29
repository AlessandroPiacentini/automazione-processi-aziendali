namespace GECO.Omni.Abstractions;

/// <summary>
/// Rappresenta una singola capacità che l'agente AI può invocare.
/// Ogni implementazione possiede la propria definizione (schema inviato al provider LLM),
/// la logica di validazione e la logica di esecuzione.
/// </summary>
public interface IAgentTool
{
    /// <summary>Deve corrispondere esattamente al nome della funzione dichiarato in <see cref="GetDefinition"/>.</summary>
    string ToolName { get; }

    /// <summary>Restituisce lo schema del tool inviato al modello ad ogni richiesta.</summary>
    AiFunctionTool GetDefinition();

    /// <summary>
    /// Valida ed esegue la chiamata tool. Non lancia mai eccezioni — restituisce sempre un risultato.
    /// </summary>
    Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default);

    /// <summary>
    /// Restituisce <see langword="true"/> quando il tool ha una sorgente dati valida configurata
    /// e deve essere incluso nella lista dei tool inviati al modello.
    /// </summary>
    bool IsEnabled() => true;
}
