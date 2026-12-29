using System.Text.Json;
using GECO.Omni.Abstractions;

namespace GECO.Omni.Cqs.Core.Tests.Fakes;

/// <summary>
/// Fake di <see cref="IAiResponsesClient"/> per i test dell'estrazione documentale: risponde a
/// <c>OneShotAsync&lt;T&gt;</c> con l'oggetto precostituito passato al costruttore (percorso testo,
/// <see cref="SchemaGuidedDocumentExtractor"/>) e a <c>CreateResponseAsync</c> con lo stesso oggetto
/// serializzato in <see cref="AiResponse.Text"/> (percorso immagine, <see cref="VisionDocumentExtractor"/>,
/// R4 — non esiste una forma di <c>OneShotAsync</c> che accetti contenuto immagine). Registra
/// l'ultimo prompt/messaggi ricevuti per le asserzioni. Tutti gli altri membri non sono usati e
/// lanciano <see cref="NotSupportedException"/>.
/// </summary>
internal sealed class FakeAiResponsesClient(object rispostaStrutturata) : IAiResponsesClient
{
    public string? UltimoPrompt { get; private set; }
    public string? UltimeIstruzioni { get; private set; }
    public AiRequestOptions? UltimeOpzioni { get; private set; }

    public Task<string> OneShotAsync(
        string prompt, string? model = null, string? instructions = null, float? temperature = null,
        int? maxOutputTokens = null, IReadOnlyList<AiTool>? tools = null, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task<T> OneShotAsync<T>(
        string prompt, string? model = null, string? instructions = null, float? temperature = null,
        int? maxOutputTokens = null, IReadOnlyList<AiTool>? tools = null, CancellationToken ct = default)
    {
        UltimoPrompt = prompt;
        UltimeIstruzioni = instructions;
        return Task.FromResult((T)rispostaStrutturata);
    }

    public IAsyncEnumerable<string> OneShotStreamingAsync(
        string prompt, string? model = null, string? instructions = null, float? temperature = null,
        int? maxOutputTokens = null, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task<AiResponse> CreateResponseAsync(AiRequestOptions options, CancellationToken ct = default)
    {
        UltimeOpzioni = options;
        UltimeIstruzioni = options.Instructions;
        UltimoPrompt = options.Messages?.SelectMany(m => m.ContentParts ?? []).FirstOrDefault(p => p.Text is not null)?.Text
            ?? options.Messages?.FirstOrDefault()?.Content;
        return Task.FromResult(new AiResponse { Id = "fake-response", Text = JsonSerializer.Serialize(rispostaStrutturata) });
    }

    public IAsyncEnumerable<AiStreamingUpdate> CreateResponseStreamingAsync(AiRequestOptions options, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task<AiResponse> ContinueResponseAsync(
        string previousResponseId, string userMessage, AiRequestOptions? overrides = null, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public IAsyncEnumerable<AiStreamingUpdate> ContinueResponseStreamingAsync(
        string previousResponseId, string userMessage, AiRequestOptions? overrides = null, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task<string> SendChunkedAsync(
        IEnumerable<string> chunks, string? model = null, string? instructions = null,
        AiResponseFormat? responseFormat = null, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task<T> SendChunkedAsync<T>(
        IEnumerable<string> chunks, string? model = null, string? instructions = null, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task<AiResponse> GetResponseAsync(string responseId, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task<AiResponse> SubmitFunctionCallOutputsAsync(
        string previousResponseId, IEnumerable<AiFunctionCallOutput> outputs, AiRequestOptions? overrides = null, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public IAsyncEnumerable<AiStreamingUpdate> SubmitFunctionCallOutputsStreamingAsync(
        string previousResponseId, IEnumerable<AiFunctionCallOutput> outputs, AiRequestOptions? overrides = null, CancellationToken ct = default) =>
        throw new NotSupportedException();
}
