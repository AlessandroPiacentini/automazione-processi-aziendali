namespace GECO.Omni.Abstractions;

/// <summary>
/// Archivio della cronologia messaggi per conversazione, indicizzata da un ID conversazione sintetico.
/// Usato dagli adapter LLM che <b>emulano</b> la semantica responseId in stile OpenAI
/// (es. Anthropic, Gemini): questi provider non hanno stato server-side, quindi l'adapter
/// genera un responseId sintetico e persiste la cronologia qui affinché l'orchestratore
/// possa invocare <c>ContinueResponseAsync(previousResponseId, ...)</c> in modo uniforme.
/// <para>
/// L'adapter OpenAI <b>non usa</b> questo store: si affida allo stato server-side nativo.
/// </para>
/// <para>
/// L'implementazione di default è in-memory (<c>InMemoryConversationStateStore</c>).
/// Gli host possono registrare un'implementazione persistente (es. Redis) prima di
/// <c>AddGecoOmni</c>.
/// </para>
/// </summary>
public interface IConversationStateStore
{
    Task SaveAsync(string conversationId, IReadOnlyList<AiMessage> history, CancellationToken ct = default);

    Task<IReadOnlyList<AiMessage>?> GetAsync(string conversationId, CancellationToken ct = default);

    Task DeleteAsync(string conversationId, CancellationToken ct = default);
}
