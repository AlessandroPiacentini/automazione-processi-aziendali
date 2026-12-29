namespace GECO.Omni.Abstractions;

/// <summary>
/// Astrazione provider-agnostica per l'interazione con un modello LLM.
/// Ogni implementazione concreta (OpenAI, Anthropic, Gemini…) adatta questo contratto
/// alle proprie API senza esporre dettagli di trasporto agli strati superiori.
/// </summary>
public interface IAiResponsesClient
{
    /// <summary>
    /// Invia un prompt singolo e restituisce la risposta testuale completa.
    /// </summary>
    Task<string> OneShotAsync(
        string prompt,
        string? model = null,
        string? instructions = null,
        float? temperature = null,
        int? maxOutputTokens = null,
        IReadOnlyList<AiTool>? tools = null,
        CancellationToken ct = default);

    /// <summary>
    /// Variante tipizzata: deserializza la risposta nel tipo <typeparamref name="T"/> (JSON).
    /// </summary>
    Task<T> OneShotAsync<T>(
        string prompt,
        string? model = null,
        string? instructions = null,
        float? temperature = null,
        int? maxOutputTokens = null,
        IReadOnlyList<AiTool>? tools = null,
        CancellationToken ct = default);

    /// <summary>
    /// Versione in streaming: restituisce i delta di testo man mano che il modello li genera.
    /// </summary>
    IAsyncEnumerable<string> OneShotStreamingAsync(
        string prompt,
        string? model = null,
        string? instructions = null,
        float? temperature = null,
        int? maxOutputTokens = null,
        CancellationToken ct = default);

    /// <summary>
    /// Crea una nuova risposta completa a partire dalle opzioni fornite.
    /// Punto di ingresso principale per turni agentici con tool use.
    /// </summary>
    Task<AiResponse> CreateResponseAsync(
        AiRequestOptions options,
        CancellationToken ct = default);

    /// <summary>
    /// Versione in streaming di <see cref="CreateResponseAsync"/>.
    /// </summary>
    IAsyncEnumerable<AiStreamingUpdate> CreateResponseStreamingAsync(
        AiRequestOptions options,
        CancellationToken ct = default);

    /// <summary>
    /// Continua una conversazione esistente aggiungendo un messaggio utente.
    /// </summary>
    Task<AiResponse> ContinueResponseAsync(
        string previousResponseId,
        string userMessage,
        AiRequestOptions? overrides = null,
        CancellationToken ct = default);

    /// <summary>
    /// Versione in streaming di <see cref="ContinueResponseAsync"/>.
    /// </summary>
    IAsyncEnumerable<AiStreamingUpdate> ContinueResponseStreamingAsync(
        string previousResponseId,
        string userMessage,
        AiRequestOptions? overrides = null,
        CancellationToken ct = default);

    /// <summary>
    /// Invia un testo lungo suddiviso in chunk, attendendo la risposta finale aggregata.
    /// </summary>
    Task<string> SendChunkedAsync(
        IEnumerable<string> chunks,
        string? model = null,
        string? instructions = null,
        AiResponseFormat? responseFormat = null,
        CancellationToken ct = default);

    /// <summary>
    /// Variante tipizzata di <see cref="SendChunkedAsync"/>.
    /// </summary>
    Task<T> SendChunkedAsync<T>(
        IEnumerable<string> chunks,
        string? model = null,
        string? instructions = null,
        CancellationToken ct = default);

    /// <summary>
    /// Recupera una risposta già creata tramite il suo ID (solo provider stateful come OpenAI).
    /// </summary>
    Task<AiResponse> GetResponseAsync(string responseId, CancellationToken ct = default);

    /// <summary>
    /// Sottomette i risultati delle chiamate tool al modello per continuare il ciclo agentico.
    /// </summary>
    Task<AiResponse> SubmitFunctionCallOutputsAsync(
        string previousResponseId,
        IEnumerable<AiFunctionCallOutput> outputs,
        AiRequestOptions? overrides = null,
        CancellationToken ct = default);

    /// <summary>
    /// Versione in streaming di <see cref="SubmitFunctionCallOutputsAsync"/>.
    /// </summary>
    IAsyncEnumerable<AiStreamingUpdate> SubmitFunctionCallOutputsStreamingAsync(
        string previousResponseId,
        IEnumerable<AiFunctionCallOutput> outputs,
        AiRequestOptions? overrides = null,
        CancellationToken ct = default);
}
