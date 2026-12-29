#pragma warning disable OPENAI001

using GECO.Omni.Abstractions;
using GECO.Omni.Providers.OpenAi.Catalog;
using Microsoft.Extensions.Logging;
using OpenAI;
using OpenAI.Responses;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace GECO.Omni.Providers.OpenAi;

public sealed class OpenAiResponsesClient : IAiResponsesClient
{
    private readonly Func<string> _getApiKey;
    private ResponsesClient? _lazySdkClient;
    private ResponsesClient SdkClient =>
        _lazySdkClient ??= CreateSdkClient();

    private ResponsesClient CreateSdkClient()
    {
        var key = _getApiKey();
        if (string.IsNullOrEmpty(key))
            throw new InvalidOperationException(
                "OpenAI API key non configurata. Configura la chiave tramite OpenAiProviderOptions.");

        var clientOpts = new ResponsesClientOptions();
        // Provider compatibile OpenAI con endpoint custom (es. OpenRouter, Azure, LM Studio)
        if (!string.IsNullOrWhiteSpace(_options.BaseUrl))
            clientOpts.Endpoint = new Uri(_options.BaseUrl);
        if (_options.NetworkTimeout is { } timeout)
            clientOpts.NetworkTimeout = timeout;
        if (_options.MaxRetries is { } tentativi)
            clientOpts.RetryPolicy = new ClientRetryPolicy(tentativi);

        return new ResponsesClient(new ApiKeyCredential(key), clientOpts);
    }

    // Adattamenti già segnalati a livello Information (modello + nota): dopo la prima volta vanno a Debug,
    // altrimenti un client che manda temperature=0 a gpt-6 riempirebbe il log a ogni chiamata.
    private static readonly ConcurrentDictionary<string, byte> AdattamentiSegnalati = new();

    private readonly OpenAiProviderOptions _options;
    private readonly ILogger<OpenAiResponsesClient>? _logger;
    private readonly IAiUsageSink? _usageSink;
    private readonly string _providerKey;

    public OpenAiResponsesClient(
        OpenAiProviderOptions options,
        Func<string>? getApiKey = null,
        ILogger<OpenAiResponsesClient>? logger = null,
        IAiUsageSink? usageSink = null,
        string providerKey = "openai")
    {
        _options     = options;
        _getApiKey   = getApiKey ?? (() => options.ApiKey);
        _logger      = logger;
        _usageSink   = usageSink;
        _providerKey = providerKey;
        _logger?.LogInformation("OpenAiResponsesClient — nuova istanza scoped creata (chiave lazy)");
    }

    public async Task<string> OneShotAsync(
        string prompt,
        string? model = null,
        string? instructions = null,
        float? temperature = null,
        int? maxOutputTokens = null,
        IReadOnlyList<AiTool>? tools = null,
        CancellationToken ct = default)
    {
        var effectiveModel = model ?? _options.Model;
        var sdkOptions = BuildBaseOptions(effectiveModel);
        sdkOptions.InputItems.Add(ResponseItem.CreateUserMessageItem(prompt));
        if (tools is not null)
            foreach (var tool in tools)
                sdkOptions.Tools.Add(MapTool(tool));
        ApplyCommonSettings(sdkOptions, instructions, temperature, maxOutputTokens);

        _logger?.LogDebug("OpenAI OneShot — model={Model}", effectiveModel);

        var response = await CallTrackedAsync(effectiveModel, null, () => SdkClient.CreateResponseAsync(sdkOptions, ct), ct);
        return response.Value.GetOutputText() ?? string.Empty;
    }

    public async Task<T> OneShotAsync<T>(
        string prompt,
        string? model = null,
        string? instructions = null,
        float? temperature = null,
        int? maxOutputTokens = null,
        IReadOnlyList<AiTool>? tools = null,
        CancellationToken ct = default)
    {
        var effectiveModel = model ?? _options.Model;
        var sdkOptions = BuildBaseOptions(effectiveModel);
        var effectivePrompt = prompt.Contains("json", StringComparison.OrdinalIgnoreCase)
            ? prompt
            : prompt + "\n\nRespond in json format.";
        sdkOptions.InputItems.Add(ResponseItem.CreateUserMessageItem(effectivePrompt));
        sdkOptions.TextOptions = new ResponseTextOptions
        {
            TextFormat = ResponseTextFormat.CreateJsonObjectFormat()
        };
        if (tools is not null)
            foreach (var tool in tools)
                sdkOptions.Tools.Add(MapTool(tool));
        ApplyCommonSettings(sdkOptions, instructions, temperature, maxOutputTokens);

        _logger?.LogDebug("OpenAI OneShotAsync<T> — model={Model}, format=json_object", effectiveModel);

        var response = await CallTrackedAsync(effectiveModel, null, () => SdkClient.CreateResponseAsync(sdkOptions, ct), ct);

        var json = response.Value.GetOutputText() ?? string.Empty;
        return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
               ?? throw new InvalidOperationException("Deserialization returned null.");
    }

    public async IAsyncEnumerable<string> OneShotStreamingAsync(
        string prompt,
        string? model = null,
        string? instructions = null,
        float? temperature = null,
        int? maxOutputTokens = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var effectiveModel = model ?? _options.Model;
        var sdkOptions = BuildBaseOptions(effectiveModel);
        sdkOptions.InputItems.Add(ResponseItem.CreateUserMessageItem(prompt));
        sdkOptions.StreamingEnabled = true;
        ApplyCommonSettings(sdkOptions, instructions, temperature, maxOutputTokens);

        _logger?.LogDebug("OpenAI OneShotStreaming — model={Model}", effectiveModel);

        // Il consumo di uno stream arriva solo all'evento di completamento: se non ci si arriva (errore, annullamento) si lascia comunque la traccia.
        var inizio = TimeProvider.System.GetUtcNow();
        var riportata = false;
        try
        {
            await foreach (var update in ConvertiErrori(SdkClient.CreateResponseStreamingAsync(sdkOptions, ct), ct,
                               ex => { riportata = true; AiUsageReporting.Report(_usageSink, AiUsageReporting.Failure(_providerKey, effectiveModel, ex, null, inizio)); }))
            {
                if (update is StreamingResponseCompletedUpdate fine)
                {
                    riportata = true;
                    ReportSuccess(effectiveModel, fine.Response, null, inizio, null);
                }
                if (update is StreamingResponseOutputTextDeltaUpdate delta
                    && !string.IsNullOrEmpty(delta.Delta))
                {
                    yield return delta.Delta;
                }
            }
        }
        finally
        {
            if (!riportata)
                AiUsageReporting.Report(_usageSink, AiUsageReporting.Cancelled(_providerKey, effectiveModel, null, inizio));
        }
    }

    public async Task<AiResponse> CreateResponseAsync(
        AiRequestOptions options,
        CancellationToken ct = default)
    {
        var effectiveModel = options.Model ?? _options.Model;
        var sdkOptions = BuildSdkOptions(options);
        _logger?.LogDebug("OpenAI CreateResponse — model={Model}", sdkOptions.Model);
        var response = await CallTrackedAsync(effectiveModel, options.Metadata, () => SdkClient.CreateResponseAsync(sdkOptions, ct), ct);
        return MapResponse(response.Value);
    }

    public async IAsyncEnumerable<AiStreamingUpdate> CreateResponseStreamingAsync(
        AiRequestOptions options,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var sdkOptions = BuildSdkOptions(options);
        sdkOptions.StreamingEnabled = true;
        _logger?.LogDebug("OpenAI CreateResponseStreaming — model={Model}", sdkOptions.Model);

        var pendingFunctionCalls = new Dictionary<string, string>();
        var modello = options.Model ?? _options.Model;
        var inizio = TimeProvider.System.GetUtcNow();
        var riportata = false;
        try
        {
            await foreach (var update in ConvertiErrori(SdkClient.CreateResponseStreamingAsync(sdkOptions, ct), ct,
                               ex => { riportata = true; AiUsageReporting.Report(_usageSink, AiUsageReporting.Failure(_providerKey, modello, ex, options.Metadata, inizio)); }))
            {
                if (update is StreamingResponseCompletedUpdate fine)
                {
                    riportata = true;
                    ReportSuccess(modello, fine.Response, options.Metadata, inizio, null);
                }
                yield return MapStreamingUpdate(update, pendingFunctionCalls);
            }
        }
        finally
        {
            if (!riportata)
                AiUsageReporting.Report(_usageSink, AiUsageReporting.Cancelled(_providerKey, modello, options.Metadata, inizio));
        }
    }

    public async Task<AiResponse> ContinueResponseAsync(
        string previousResponseId,
        string userMessage,
        AiRequestOptions? overrides = null,
        CancellationToken ct = default)
    {
        var opts = CloneOrNew(overrides);
        opts.PreviousResponseId = previousResponseId;
        opts.Messages = [AiMessage.User(userMessage)];
        return await CreateResponseAsync(opts, ct);
    }

    public async IAsyncEnumerable<AiStreamingUpdate> ContinueResponseStreamingAsync(
        string previousResponseId,
        string userMessage,
        AiRequestOptions? overrides = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var opts = CloneOrNew(overrides);
        opts.PreviousResponseId = previousResponseId;
        opts.Messages = [AiMessage.User(userMessage)];

        await foreach (var update in CreateResponseStreamingAsync(opts, ct))
            yield return update;
    }

    public async Task<AiResponse> SubmitFunctionCallOutputsAsync(
        string previousResponseId,
        IEnumerable<AiFunctionCallOutput> outputs,
        AiRequestOptions? overrides = null,
        CancellationToken ct = default)
    {
        var opts = CloneOrNew(overrides);
        opts.PreviousResponseId = previousResponseId;
        opts.FunctionCallOutputs = [.. outputs];
        return await CreateResponseAsync(opts, ct);
    }

    public async IAsyncEnumerable<AiStreamingUpdate> SubmitFunctionCallOutputsStreamingAsync(
        string previousResponseId,
        IEnumerable<AiFunctionCallOutput> outputs,
        AiRequestOptions? overrides = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var opts = CloneOrNew(overrides);
        opts.PreviousResponseId = previousResponseId;
        opts.FunctionCallOutputs = [.. outputs];

        await foreach (var update in CreateResponseStreamingAsync(opts, ct))
            yield return update;
    }

    public async Task<string> SendChunkedAsync(
        IEnumerable<string> chunks,
        string? model = null,
        string? instructions = null,
        AiResponseFormat? responseFormat = null,
        CancellationToken ct = default)
    {
        var list = chunks.ToList();
        if (list.Count == 0) throw new ArgumentException("Chunks cannot be empty.", nameof(chunks));
        if (list.Count == 1) return await OneShotAsync(list[0], model, instructions, ct: ct);

        var opts = new AiRequestOptions
        {
            Messages       = [AiMessage.User(list[0])],
            Instructions   = instructions ?? _options.Instructions,
            Model          = model ?? _options.Model,
            Temperature    = 0f,
            StoreOutput    = true,
            TruncationMode = AiTruncationMode.Auto,
            ResponseFormat = responseFormat,
        };
        var response = await CreateResponseAsync(opts, ct);
        for (int i = 1; i < list.Count; i++)
            response = await ContinueResponseAsync(response.Id, list[i], ct: ct);
        return response.Text ?? string.Empty;
    }

    public async Task<T> SendChunkedAsync<T>(
        IEnumerable<string> chunks,
        string? model = null,
        string? instructions = null,
        CancellationToken ct = default)
    {
        var json = await SendChunkedAsync(chunks, model, instructions,
            responseFormat: AiResponseFormat.JsonObject(), ct: ct);
        return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
               ?? throw new InvalidOperationException("Deserialization returned null.");
    }

    public async Task<AiResponse> GetResponseAsync(
        string responseId,
        CancellationToken ct = default)
    {
        _logger?.LogDebug("OpenAI GetResponse — id={Id}", responseId);
        var result = await CallAsync(() => SdkClient.GetResponseAsync(responseId, cancellationToken: ct));
        return MapResponse(result.Value);
    }

    // ─── SDK option builders ────────────────────────────────────────────────

    private static CreateResponseOptions BuildBaseOptions(string model) =>
        new() { Model = model };

    private CreateResponseOptions BuildSdkOptions(AiRequestOptions opts)
    {
        var model = opts.Model ?? _options.Model;
        var sdkOptions = BuildBaseOptions(model);

        if (opts.Messages != null)
            foreach (var msg in opts.Messages)
                sdkOptions.InputItems.Add(MapMessage(msg));

        if (opts.FunctionCallOutputs != null)
            foreach (var o in opts.FunctionCallOutputs)
                sdkOptions.InputItems.Add(
                    ResponseItem.CreateFunctionCallOutputItem(o.CallId, o.OutputJson));

        if (!string.IsNullOrWhiteSpace(opts.PreviousResponseId))
            sdkOptions.PreviousResponseId = opts.PreviousResponseId;

        if (opts.StoreOutput.HasValue)
            sdkOptions.StoredOutputEnabled = opts.StoreOutput.Value;

        if (opts.Metadata != null)
            foreach (var (k, v) in opts.Metadata)
                sdkOptions.Metadata[k] = v;

        if (opts.Tools != null)
            foreach (var tool in opts.Tools)
                sdkOptions.Tools.Add(MapTool(tool));

        if (opts.ToolChoice != null)
            sdkOptions.ToolChoice = MapToolChoice(opts.ToolChoice);

        if (opts.ResponseFormat != null)
            sdkOptions.TextOptions = MapResponseFormat(opts.ResponseFormat);

        if (opts.TruncationMode.HasValue)
            sdkOptions.TruncationMode = opts.TruncationMode == AiTruncationMode.Disabled
                ? ResponseTruncationMode.Disabled
                : ResponseTruncationMode.Auto;

        if (opts.ServiceTier is { } tier)
            sdkOptions.ServiceTier = tier switch
            {
                AiServiceTier.Flex    => ResponseServiceTier.Flex,
                AiServiceTier.Default => ResponseServiceTier.Default,
                _                     => ResponseServiceTier.Auto,
            };

        if (!string.IsNullOrWhiteSpace(opts.PromptCacheKey))
            sdkOptions.PromptCacheKey = opts.PromptCacheKey;

        // La Responses API non ha «seed»: AiRequestOptions.Seed vale solo per Chat Completions.

        // Per ultimo: verbosity va dentro TextOptions, che il formato della risposta ha appena impostato.
        ApplyCommonSettings(sdkOptions, opts.Instructions, opts.Temperature, opts.MaxOutputTokens,
            opts.Reasoning, opts.Verbosity);

        return sdkOptions;
    }

    /// <summary>
    /// Istruzioni, token massimi e i parametri che dipendono dal modello: temperature, ragionamento,
    /// verbosity. Questi ultimi passano da <see cref="AiModelCapabilities"/>, che li adatta a quello che
    /// il modello accetta (prima: temperature tolta solo ai modelli il cui nome comincia per «o», e gpt-5/6
    /// la ricevevano comunque). Va chiamato dopo aver impostato <c>TextOptions</c>.
    /// </summary>
    private void ApplyCommonSettings(
        CreateResponseOptions sdkOptions,
        string? instructions,
        float? temperature,
        int? maxOutputTokens,
        AiReasoningOptions? reasoning = null,
        AiVerbosity? verbosity = null)
    {
        var effectiveInstructions = instructions ?? _options.Instructions;
        if (!string.IsNullOrWhiteSpace(effectiveInstructions))
            sdkOptions.Instructions = effectiveInstructions;

        var effectiveMaxTokens = maxOutputTokens ?? _options.MaxOutputTokens;
        if (effectiveMaxTokens.HasValue)
            sdkOptions.MaxOutputTokenCount = effectiveMaxTokens.Value;

        var capacita = OpenAiModelCapabilities.For(sdkOptions.Model);
        var piano = capacita.Plan(
            temperature ?? _options.Temperature,
            reasoning?.EffortLevel ?? _options.ReasoningEffort,
            verbosity ?? _options.Verbosity);
        SegnalaAdattamenti(sdkOptions.Model, piano);

        if (piano.Temperature is { } t)
            sdkOptions.Temperature = t;

        if (piano.ReasoningEffort is { } effort)
        {
            sdkOptions.ReasoningOptions = new ResponseReasoningOptions { ReasoningEffortLevel = MapEffort(effort) };
            if (reasoning?.Summary is { } summary && effort != AiReasoningEffortLevel.None)
                sdkOptions.ReasoningOptions.ReasoningSummaryVerbosity = summary switch
                {
                    AiReasoningSummary.Concise  => ResponseReasoningSummaryVerbosity.Concise,
                    AiReasoningSummary.Detailed => ResponseReasoningSummaryVerbosity.Detailed,
                    _                           => ResponseReasoningSummaryVerbosity.Auto,
                };
        }

        // L'SDK 2.14 non ha una proprietà tipizzata per text.verbosity: si scrive nel JSON della richiesta.
        if (piano.Verbosity is { } v)
        {
            sdkOptions.TextOptions ??= new ResponseTextOptions();
#pragma warning disable SCME0001 // JsonPatch è marcato sperimentale: è l'unico modo, finché l'SDK non tipizza verbosity
            sdkOptions.TextOptions.Patch.Set("$.verbosity"u8, v.ToString().ToLowerInvariant());
#pragma warning restore SCME0001
        }
    }

    private static ResponseReasoningEffortLevel MapEffort(AiReasoningEffortLevel effort) => effort switch
    {
        AiReasoningEffortLevel.None    => ResponseReasoningEffortLevel.None,
        AiReasoningEffortLevel.Minimal => ResponseReasoningEffortLevel.Minimal,
        AiReasoningEffortLevel.Low     => ResponseReasoningEffortLevel.Low,
        AiReasoningEffortLevel.High    => ResponseReasoningEffortLevel.High,
        AiReasoningEffortLevel.XHigh   => ResponseReasoningEffortLevel.ExtraHigh,
        AiReasoningEffortLevel.Max     => ResponseReasoningEffortLevel.Max,
        _                              => ResponseReasoningEffortLevel.Medium,
    };

    private void SegnalaAdattamenti(string? model, AiModelRequestPlan piano)
    {
        if (_logger is null) return;
        foreach (var nota in piano.Adjustments)
        {
            if (AdattamentiSegnalati.TryAdd($"{model}|{nota}", 0))
                _logger.LogInformation("OpenAI {Model}: {Nota}", model, nota);
            else
                _logger.LogDebug("OpenAI {Model}: {Nota}", model, nota);
        }
    }

    /// <summary>Gli errori HTTP dell'SDK diventano <see cref="AiHttpException"/> su tutte le chiamate, non solo su CreateResponse.</summary>
    private static async Task<ClientResult<T>> CallAsync<T>(Func<Task<ClientResult<T>>> chiamata)
    {
        try
        {
            return await chiamata();
        }
        catch (ClientResultException ex)
        {
            throw new AiHttpException(ex.Status, ex.Message, ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or AggregateException)
        {
            // stato 0 = nessuna risposta (rete, server irraggiungibile)
            throw new AiHttpException(0, $"OpenAI non raggiungibile: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Lo streaming è il percorso principale dell'orchestratore: gli errori HTTP dell'SDK (<see cref="ClientResultException"/>) escono come <see cref="AiHttpException"/> anche da qui.
    /// Non si può avvolgere in try/catch un <c>yield</c>: si scorre l'enumeratore a mano.
    /// </summary>
    private static async IAsyncEnumerable<T> ConvertiErrori<T>(
        IAsyncEnumerable<T> sorgente, [EnumeratorCancellation] CancellationToken ct, Action<AiHttpException>? alFallimento = null)
    {
        await using var e = sorgente.GetAsyncEnumerator(ct);
        while (true)
        {
            bool c;
            try
            {
                c = await e.MoveNextAsync();
            }
            catch (ClientResultException ex)
            {
                var errore = new AiHttpException(ex.Status, ex.Message, ex);
                alFallimento?.Invoke(errore);
                throw errore;
            }

            if (!c)
                yield break;
            yield return e.Current;
        }
    }

    /// <summary>
    /// Una chiamata che passa dal sink: a risposta arrivata si consegna il record con l'uso, il modello effettivo, l'id della risposta e
    /// della richiesta; su un errore HTTP o un annullamento si consegna il fallimento (senza uso) e poi si rilancia. Il sink parte
    /// in modo sincrono, nello stesso flusso della chiamata.
    /// </summary>
    private async Task<ClientResult<ResponseResult>> CallTrackedAsync(
        string model, IReadOnlyDictionary<string, string>? metadata,
        Func<Task<ClientResult<ResponseResult>>> chiamata, CancellationToken ct)
    {
        var inizio = TimeProvider.System.GetUtcNow();
        try
        {
            var risposta = await CallAsync(chiamata);
            ReportSuccess(model, risposta.Value, metadata, inizio, RequestIdOf(risposta));
            return risposta;
        }
        catch (AiHttpException ex)
        {
            AiUsageReporting.Report(_usageSink, AiUsageReporting.Failure(_providerKey, model, ex, metadata, inizio));
            throw;
        }
        catch (OperationCanceledException ex) when (ct.IsCancellationRequested)
        {
            AiUsageReporting.Report(_usageSink, AiUsageReporting.Failure(_providerKey, model, ex, metadata, inizio));
            throw;
        }
    }

    private void ReportSuccess(string model, ResponseResult r, IReadOnlyDictionary<string, string>? metadata, DateTimeOffset inizio, string? requestId) =>
        AiUsageReporting.Report(_usageSink,
            AiUsageReporting.Success(_providerKey, model, r.Model, MapUsage(r.Usage), r.Id, requestId, r.ServiceTier?.ToString(), metadata, inizio));

    /// <summary>L'identificativo della richiesta HTTP (header del fornitore), quello che chiede il supporto per una contestazione.</summary>
    private static string? RequestIdOf(ClientResult risposta) =>
        risposta.GetRawResponse().Headers.TryGetValue("x-request-id", out var id) ? id : null;

    private static AiUsage? MapUsage(ResponseTokenUsage? u) => u is null
        ? null
        : new AiUsage
        {
            InputTokens           = u.InputTokenCount,
            OutputTokens          = u.OutputTokenCount,
            CachedInputTokens     = u.InputTokenDetails?.CachedTokenCount ?? 0,
            CacheWriteInputTokens = u.InputTokenDetails?.CacheWriteTokenCount ?? 0,
            ReasoningTokens       = u.OutputTokenDetails?.ReasoningTokenCount ?? 0,
        };

    // ─── Mapping helpers ────────────────────────────────────────────────────

    private static ResponseItem MapMessage(AiMessage msg)
    {
        if (msg.ContentParts != null && msg.Role == AiMessageRole.User)
        {
            var parts = msg.ContentParts.Select(MapContentPart);
            return ResponseItem.CreateUserMessageItem(parts);
        }

        var text = msg.Content ?? string.Empty;
        return msg.Role switch
        {
            AiMessageRole.Developer => ResponseItem.CreateDeveloperMessageItem(text),
            AiMessageRole.Assistant => ResponseItem.CreateAssistantMessageItem(text),
            _                       => ResponseItem.CreateUserMessageItem(text)
        };
    }

    private static ResponseContentPart MapContentPart(AiContentPart part) => part.Kind switch
    {
        AiContentPartKind.Image when part.ImageUrl != null
            => ResponseContentPart.CreateInputImagePart(
                new Uri(part.ImageUrl),
                MapImageDetail(part.Detail)),

        AiContentPartKind.Image when part.ImageBase64 != null
            => ResponseContentPart.CreateInputImagePart(
                new Uri($"data:{part.ImageMediaType ?? "image/jpeg"};base64,{part.ImageBase64}"),
                MapImageDetail(part.Detail)),

        _ => ResponseContentPart.CreateInputTextPart(part.Text ?? string.Empty)
    };

    private static ResponseImageDetailLevel MapImageDetail(AiImageDetail detail) => detail switch
    {
        AiImageDetail.Low  => ResponseImageDetailLevel.Low,
        AiImageDetail.High => ResponseImageDetailLevel.High,
        _                  => ResponseImageDetailLevel.Auto
    };

    private static ResponseTool MapTool(AiTool tool) => tool switch
    {
        AiWebSearchTool
            => ResponseTool.CreateWebSearchTool(),

        AiFileSearchTool fst
            => ResponseTool.CreateFileSearchTool(vectorStoreIds: fst.VectorStoreIds),

        AiCodeInterpreterTool cit
            => ResponseTool.CreateCodeInterpreterTool(
                string.IsNullOrWhiteSpace(cit.ContainerId)
                    ? new CodeInterpreterToolContainer(
                        new AutomaticCodeInterpreterToolContainerConfiguration())
                    : new CodeInterpreterToolContainer(cit.ContainerId)),

        AiFunctionTool ft
            => ResponseTool.CreateFunctionTool(
                functionName: ft.Name,
                functionParameters: ft.ParametersJson != null
                    ? BinaryData.FromString(ft.ParametersJson)
                    : BinaryData.FromString("{}"),
                strictModeEnabled: ft.Strict ? true : null,
                functionDescription: ft.Description),

        _ => throw new InvalidOperationException($"Unsupported tool type: {tool.GetType().Name}")
    };

    private static ResponseToolChoice MapToolChoice(AiToolChoice tc) => tc.Kind switch
    {
        AiToolChoiceKind.None     => ResponseToolChoice.CreateNoneChoice(),
        AiToolChoiceKind.Required => ResponseToolChoice.CreateRequiredChoice(),
        AiToolChoiceKind.Function => ResponseToolChoice.CreateFunctionChoice(tc.FunctionName!),
        _                         => ResponseToolChoice.CreateAutoChoice()
    };

    private static ResponseTextOptions MapResponseFormat(AiResponseFormat fmt) => fmt.Kind switch
    {
        AiResponseFormatKind.JsonObject
            => new ResponseTextOptions { TextFormat = ResponseTextFormat.CreateJsonObjectFormat() },

        AiResponseFormatKind.JsonSchema
            => new ResponseTextOptions
            {
                TextFormat = ResponseTextFormat.CreateJsonSchemaFormat(
                    jsonSchemaFormatName: fmt.SchemaName!,
                    jsonSchema: BinaryData.FromString(fmt.SchemaJson!),
                    jsonSchemaFormatDescription: fmt.SchemaDescription,
                    jsonSchemaIsStrict: fmt.Strict ? true : null)
            },

        _ => new ResponseTextOptions { TextFormat = ResponseTextFormat.CreateTextFormat() }
    };

    private static AiResponse MapResponse(ResponseResult result)
    {
        var toolCalls = result.OutputItems
            .OfType<FunctionCallResponseItem>()
            .Select(f => new AiToolCall
            {
                FunctionName  = f.FunctionName,
                CallId        = f.CallId,
                ArgumentsJson = f.FunctionArguments.ToString(),
            })
            .ToList();

        return new AiResponse
        {
            Id        = result.Id,
            Text      = result.GetOutputText(),
            Status    = result.Status?.ToString(),
            Usage     = MapUsage(result.Usage),
            Model     = result.Model,
            ServiceTier = result.ServiceTier?.ToString(),
            ToolCalls = toolCalls
        };
    }

    private static AiStreamingUpdate MapStreamingUpdate(
        StreamingResponseUpdate update,
        Dictionary<string, string> pendingFunctionCalls) =>
        update switch
        {
            StreamingResponseCreatedUpdate created => new AiStreamingUpdate
            {
                Kind       = AiStreamingUpdateKind.ResponseCreated,
                ResponseId = created.Response.Id,
            },

            StreamingResponseOutputTextDeltaUpdate delta => new AiStreamingUpdate
            {
                Kind      = AiStreamingUpdateKind.TextDelta,
                TextDelta = delta.Delta,
            },

            StreamingResponseOutputItemAddedUpdate { Item: FunctionCallResponseItem fnItem }
                => TrackAndEmit(fnItem, pendingFunctionCalls),

            StreamingResponseFunctionCallArgumentsDoneUpdate fnDone => new AiStreamingUpdate
            {
                Kind     = AiStreamingUpdateKind.ToolCallDone,
                ToolCall = new AiToolCall
                {
                    FunctionName  = pendingFunctionCalls.GetValueOrDefault(fnDone.ItemId, string.Empty),
                    CallId        = fnDone.ItemId,
                    ArgumentsJson = fnDone.FunctionArguments.ToString(),
                },
            },

            StreamingResponseCompletedUpdate => new AiStreamingUpdate { Kind = AiStreamingUpdateKind.Done },

            _ => new AiStreamingUpdate { Kind = AiStreamingUpdateKind.Other },
        };

    private static AiStreamingUpdate TrackAndEmit(
        FunctionCallResponseItem fnItem,
        Dictionary<string, string> pendingFunctionCalls)
    {
        pendingFunctionCalls[fnItem.Id] = fnItem.FunctionName;
        return new AiStreamingUpdate { Kind = AiStreamingUpdateKind.Other };
    }

    private static AiRequestOptions CloneOrNew(AiRequestOptions? source) =>
        source == null
            ? new AiRequestOptions()
            : new AiRequestOptions
            {
                Model          = source.Model,
                Instructions   = source.Instructions,
                Temperature    = source.Temperature,
                Seed           = source.Seed,
                MaxOutputTokens = source.MaxOutputTokens,
                Tools          = source.Tools,
                ToolChoice     = source.ToolChoice,
                Reasoning      = source.Reasoning,
                ResponseFormat = source.ResponseFormat,
                TruncationMode = source.TruncationMode,
                StoreOutput    = source.StoreOutput,
                Metadata       = source.Metadata,
                Verbosity      = source.Verbosity,
                ServiceTier    = source.ServiceTier,
                PromptCacheKey = source.PromptCacheKey,
            };
}

#pragma warning restore OPENAI001
