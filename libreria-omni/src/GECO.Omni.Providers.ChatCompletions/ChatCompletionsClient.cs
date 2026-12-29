// OPENAI001: ragionamento e service tier di Chat Completions sono ancora «evaluation» nell'SDK 2.14,
// come i membri della Responses API già usati in Providers.OpenAi.
#pragma warning disable OPENAI001

using GECO.Omni.Abstractions;
using GECO.Omni.Providers.OpenAi.Catalog;
using Microsoft.Extensions.Logging;
using OpenAI;
using OpenAI.Chat;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace GECO.Omni.Providers.ChatCompletions;

/// <summary>
/// <see cref="IAiResponsesClient"/> implementation for any endpoint that exposes the
/// OpenAI-compatible <c>/v1/chat/completions</c> contract (OpenRouter, Azure OpenAI, LM Studio, …).
/// <para>
/// Conversation state is maintained in-memory using a synthetic response-id dictionary,
/// mirroring the stateful semantics of the OpenAI Responses API for callers that rely on
/// <c>PreviousResponseId</c>-based continuations.
/// </para>
/// </summary>
public sealed class ChatCompletionsClient : IAiResponsesClient
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition      = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly ConcurrentDictionary<string, string> _convStore = new();

    private readonly ChatCompletionsProviderOptions        _options;
    private readonly Func<string>                          _getApiKey;
    private readonly ILogger<ChatCompletionsClient>?       _logger;
    private readonly IAiUsageSink?                         _usageSink;
    private readonly string                                _providerKey;

    /// <param name="providerKey">La chiave con cui il provider è registrato («openrouter», «openai»…): finisce nei record di consumo, così una chiamata non si prezza come un'altra.</param>
    public ChatCompletionsClient(
        ChatCompletionsProviderOptions          options,
        Func<string>?                           getApiKey   = null,
        ILogger<ChatCompletionsClient>?         logger      = null,
        IAiUsageSink?                           usageSink   = null,
        string                                  providerKey = "chat-completions")
    {
        _options     = options;
        _getApiKey   = getApiKey ?? (() => options.ApiKey);
        _logger      = logger;
        _usageSink   = usageSink;
        _providerKey = providerKey;
    }

    // ─── One-shot helpers ─────────────────────────────────────────────────────

    public async Task<string> OneShotAsync(
        string                  prompt,
        string?                 model           = null,
        string?                 instructions    = null,
        float?                  temperature     = null,
        int?                    maxOutputTokens = null,
        IReadOnlyList<AiTool>?  tools           = null,
        CancellationToken       ct              = default)
    {
        var effectiveModel = model ?? _options.Model;
        var messages   = BuildInitialMessages(instructions, prompt);
        var opts       = BuildChatOptions(effectiveModel, tools, temperature, maxOutputTokens);
        ClientResult<ChatCompletion> completion;
        var inizio = TimeProvider.System.GetUtcNow();
        try
        {
            completion = await GetChatClient(effectiveModel).CompleteChatAsync(messages, opts, ct);
        }
        catch (ClientResultException ex)
        {
            throw Fallita(new AiHttpException(ex.Status, ex.Message, ex), effectiveModel, null, inizio);
        }
        catch (Exception ex) when (ex is HttpRequestException or AggregateException)
        {
            // stato 0 = nessuna risposta (rete, server irraggiungibile): il tipo dell'SDK non esce da qui
            throw Fallita(new AiHttpException(0, $"Endpoint non raggiungibile: {ex.Message}", ex), effectiveModel, null, inizio);
        }
        catch (OperationCanceledException ex) when (ct.IsCancellationRequested)
        {
            AiUsageReporting.Report(_usageSink, AiUsageReporting.Failure(_providerKey, effectiveModel, ex, null, inizio));
            throw;
        }
        ReportSuccess(effectiveModel, completion.Value, null, inizio, completion);
        return ExtractText(completion.Value) ?? string.Empty;
    }

    public async Task<T> OneShotAsync<T>(
        string                  prompt,
        string?                 model           = null,
        string?                 instructions    = null,
        float?                  temperature     = null,
        int?                    maxOutputTokens = null,
        IReadOnlyList<AiTool>?  tools           = null,
        CancellationToken       ct              = default)
    {
        var effectivePrompt = prompt.Contains("json", StringComparison.OrdinalIgnoreCase)
            ? prompt
            : prompt + "\n\nRespond in json format.";
        var json = await OneShotAsync(effectivePrompt, model, instructions, temperature, maxOutputTokens, tools, ct);
        return JsonSerializer.Deserialize<T>(json, JsonOpts)
               ?? throw new InvalidOperationException("Deserialization returned null.");
    }

    public async IAsyncEnumerable<string> OneShotStreamingAsync(
        string                  prompt,
        string?                 model           = null,
        string?                 instructions    = null,
        float?                  temperature     = null,
        int?                    maxOutputTokens = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var text = await OneShotAsync(prompt, model, instructions, temperature, maxOutputTokens, ct: ct);
        if (!string.IsNullOrEmpty(text))
            yield return text;
    }

    // ─── Core stateful API ────────────────────────────────────────────────────

    public async Task<AiResponse> CreateResponseAsync(
        AiRequestOptions  options,
        CancellationToken ct = default)
    {
        var effectiveModel = options.Model ?? _options.Model;
        var history        = LoadOrBuildHistory(options);

        if (options.FunctionCallOutputs is { Count: > 0 })
            foreach (var o in options.FunctionCallOutputs)
                history.Add(new ConvMessage("tool", Content: o.OutputJson, ToolCallId: o.CallId));

        var chatMessages    = history.Select(ToChatMessage).ToList();
        var chatOpts        = BuildChatOptions(effectiveModel, options.Tools, options.Temperature, options.MaxOutputTokens,
                                               options.ToolChoice, options.Seed, options.ResponseFormat,
                                               options.Reasoning, options.Verbosity, options.ServiceTier, options.PromptCacheKey);
        var toolChoiceLabel = chatOpts.ToolChoice?.ToString() ?? "(none)";

        _logger?.LogInformation(
            "ChatCompletions→API model={Model} messages={MsgCount} tools={ToolCount} tool_choice={ToolChoice}",
            effectiveModel, chatMessages.Count, chatOpts.Tools.Count, toolChoiceLabel);

        ClientResult<ChatCompletion> completion;
        var inizio = TimeProvider.System.GetUtcNow();
        try
        {
            completion = await GetChatClient(effectiveModel).CompleteChatAsync(chatMessages, chatOpts, ct);
        }
        catch (ClientResultException ex)
        {
            _logger?.LogError("ChatCompletions HTTP {Status}: {Msg}", ex.Status, ex.Message);
            throw Fallita(new AiHttpException((int)ex.Status, ex.Message, ex), effectiveModel, options.Metadata, inizio);
        }
        catch (Exception ex) when (ex is HttpRequestException or AggregateException)
        {
            _logger?.LogError("ChatCompletions rete: {Msg}", ex.Message);
            throw Fallita(new AiHttpException(0, $"Endpoint non raggiungibile: {ex.Message}", ex), effectiveModel, options.Metadata, inizio);
        }
        catch (OperationCanceledException ex) when (ct.IsCancellationRequested)
        {
            AiUsageReporting.Report(_usageSink, AiUsageReporting.Failure(_providerKey, effectiveModel, ex, options.Metadata, inizio));
            throw;
        }

        var result    = completion.Value;
        var toolCalls = MapToolCalls(result);
        ReportSuccess(effectiveModel, result, options.Metadata, inizio, completion);

        _logger?.LogInformation(
            "ChatCompletions←API finish={Finish} toolCalls={Calls} textLen={TextLen} in={In} out={Out}",
            result.FinishReason.ToString(),
            toolCalls.Count,
            result.Content?.Sum(p => p.Text?.Length ?? 0) ?? 0,
            result.Usage?.InputTokenCount  ?? 0,
            result.Usage?.OutputTokenCount ?? 0);

        if (toolCalls.Count == 0 && result.Content is { Count: > 0 })
        {
            var preview = string.Concat(result.Content.Select(p => p.Text ?? ""));
            if (preview.Length > 200) preview = preview[..200] + "…";
            _logger?.LogWarning(
                "ChatCompletions: no tool calls despite tool_choice={ToolChoice}. Model text: {Preview}",
                toolChoiceLabel, preview);
        }

        if (toolCalls.Count > 0)
            history.Add(new ConvMessage("assistant",
                ToolCalls: toolCalls.Select(tc =>
                    new ConvToolCall(tc.CallId, tc.FunctionName, tc.ArgumentsJson)).ToList()));
        else
            history.Add(new ConvMessage("assistant", Content: ExtractText(result)));

        var responseId             = NewResponseId();
        _convStore[responseId]     = JsonSerializer.Serialize(history, JsonOpts);

        return new AiResponse
        {
            Id        = responseId,
            Text      = toolCalls.Count == 0 ? ExtractText(result) : null,
            Status    = "completed",
            Usage     = MapUsage(result),
            ToolCalls = toolCalls,
        };
    }

    public async IAsyncEnumerable<AiStreamingUpdate> CreateResponseStreamingAsync(
        AiRequestOptions options,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var result = await CreateResponseAsync(options, ct);

        yield return new AiStreamingUpdate { Kind = AiStreamingUpdateKind.ResponseCreated, ResponseId = result.Id };

        if (result.Text is { Length: > 0 })
            yield return new AiStreamingUpdate { Kind = AiStreamingUpdateKind.TextDelta, TextDelta = result.Text };

        foreach (var tc in result.ToolCalls)
            yield return new AiStreamingUpdate { Kind = AiStreamingUpdateKind.ToolCallDone, ToolCall = tc };

        yield return new AiStreamingUpdate { Kind = AiStreamingUpdateKind.Done };
    }

    public async Task<AiResponse> ContinueResponseAsync(
        string            previousResponseId,
        string            userMessage,
        AiRequestOptions? overrides = null,
        CancellationToken ct        = default)
    {
        var opts = CloneOrNew(overrides);
        opts.PreviousResponseId = previousResponseId;
        opts.Messages           = [AiMessage.User(userMessage)];
        return await CreateResponseAsync(opts, ct);
    }

    public async IAsyncEnumerable<AiStreamingUpdate> ContinueResponseStreamingAsync(
        string            previousResponseId,
        string            userMessage,
        AiRequestOptions? overrides = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var opts = CloneOrNew(overrides);
        opts.PreviousResponseId = previousResponseId;
        opts.Messages           = [AiMessage.User(userMessage)];
        await foreach (var update in CreateResponseStreamingAsync(opts, ct))
            yield return update;
    }

    public async Task<AiResponse> SubmitFunctionCallOutputsAsync(
        string                          previousResponseId,
        IEnumerable<AiFunctionCallOutput> outputs,
        AiRequestOptions?               overrides = null,
        CancellationToken               ct        = default)
    {
        var opts = CloneOrNew(overrides);
        opts.PreviousResponseId  = previousResponseId;
        opts.FunctionCallOutputs = [.. outputs];
        return await CreateResponseAsync(opts, ct);
    }

    public async IAsyncEnumerable<AiStreamingUpdate> SubmitFunctionCallOutputsStreamingAsync(
        string                            previousResponseId,
        IEnumerable<AiFunctionCallOutput> outputs,
        AiRequestOptions?                 overrides = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var opts = CloneOrNew(overrides);
        opts.PreviousResponseId  = previousResponseId;
        opts.FunctionCallOutputs = [.. outputs];
        await foreach (var update in CreateResponseStreamingAsync(opts, ct))
            yield return update;
    }

    public async Task<string> SendChunkedAsync(
        IEnumerable<string> chunks,
        string?             model          = null,
        string?             instructions   = null,
        AiResponseFormat?   responseFormat = null,
        CancellationToken   ct             = default)
    {
        var list = chunks.ToList();
        if (list.Count == 0) throw new ArgumentException("Chunks cannot be empty.", nameof(chunks));
        if (list.Count == 1) return await OneShotAsync(list[0], model, instructions, ct: ct);

        var opts = new AiRequestOptions
        {
            Messages     = [AiMessage.User(list[0])],
            Instructions = instructions ?? _options.Instructions,
            Model        = model ?? _options.Model,
            Temperature  = 0f,
        };
        var response = await CreateResponseAsync(opts, ct);
        for (var i = 1; i < list.Count; i++)
            response = await ContinueResponseAsync(response.Id, list[i], ct: ct);
        return response.Text ?? string.Empty;
    }

    public async Task<T> SendChunkedAsync<T>(
        IEnumerable<string> chunks,
        string?             model        = null,
        string?             instructions = null,
        CancellationToken   ct           = default)
    {
        var json = await SendChunkedAsync(chunks, model, instructions, ct: ct);
        return JsonSerializer.Deserialize<T>(json, JsonOpts)
               ?? throw new InvalidOperationException("Deserialization returned null.");
    }

    public Task<AiResponse> GetResponseAsync(string responseId, CancellationToken ct = default)
    {
        if (!_convStore.TryGetValue(responseId, out var json))
            return Task.FromResult(new AiResponse { Id = responseId, Text = null, Status = "not_found", ToolCalls = [] });

        var history = JsonSerializer.Deserialize<List<ConvMessage>>(json, JsonOpts) ?? [];
        var last    = history.LastOrDefault(m => m.Role == "assistant" && m.ToolCalls is null);
        return Task.FromResult(new AiResponse
        {
            Id        = responseId,
            Text      = last?.Content,
            Status    = "completed",
            ToolCalls = [],
        });
    }

    // ─── HTTP client factory ──────────────────────────────────────────────────

    private ChatClient GetChatClient(string model)
    {
        var key = _getApiKey();
        if (string.IsNullOrEmpty(key))
            throw new InvalidOperationException("API key not configured.");

        if (!string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            var clientOpts = new OpenAIClientOptions { Endpoint = new Uri(_options.BaseUrl) };
            return new ChatClient(model, new ApiKeyCredential(key), clientOpts);
        }
        return new ChatClient(model, key);
    }

    // ─── Conversation history helpers ─────────────────────────────────────────

    private List<ConvMessage> LoadOrBuildHistory(AiRequestOptions options)
    {
        List<ConvMessage> history;

        if (!string.IsNullOrEmpty(options.PreviousResponseId))
        {
            if (!_convStore.TryGetValue(options.PreviousResponseId, out var stored))
                throw new AiHttpException(400,
                    $"ChatCompletions local session '{options.PreviousResponseId}' not found " +
                    "(orchestrator instance replaced — RT-4 fallback will reconstruct from snapshot).");

            history = JsonSerializer.Deserialize<List<ConvMessage>>(stored, JsonOpts) ?? [];
        }
        else
        {
            history = [];
            var instructions = options.Instructions ?? _options.Instructions;
            if (!string.IsNullOrWhiteSpace(instructions))
                history.Add(new ConvMessage("system", Content: instructions));
        }

        if (options.Messages is { Count: > 0 })
            foreach (var msg in options.Messages)
                history.Add(FromAiMessage(msg));

        return history;
    }

    private static ConvMessage FromAiMessage(AiMessage msg)
    {
        var role = msg.Role switch
        {
            AiMessageRole.Developer => "system",
            AiMessageRole.Assistant => "assistant",
            _                       => "user",
        };

        // Le parti immagine vanno preservate come tali, non appiattite in testo: il chiamante più
        // rilevante (VisionDocumentExtractor, Cqs.Core) manda un documento come immagine perché il
        // testo non esiste (un PDF illeggibile/una foto) — perderla qui equivarrebbe a mandare al
        // modello un prompt vuoto senza errore, un fallimento silenzioso peggiore di uno esplicito.
        if (msg.ContentParts is { Count: > 0 } parts && parts.Any(p => p.Kind == AiContentPartKind.Image))
            return new ConvMessage(role, ContentParts: parts.Select(ToConvContentPart).ToList());

        var content = msg.Content
            ?? string.Join("\n", msg.ContentParts?.Select(p => p.Text ?? string.Empty) ?? []);
        return new ConvMessage(role, Content: content);
    }

    private static ConvContentPart ToConvContentPart(AiContentPart p) => new(
        Kind:           p.Kind == AiContentPartKind.Image ? "image" : "text",
        Text:           p.Text,
        ImageUrl:       p.ImageUrl,
        ImageBase64:    p.ImageBase64,
        ImageMediaType: p.ImageMediaType,
        Detail:         p.Detail.ToString());

    private static ChatMessage ToChatMessage(ConvMessage m) => m.Role switch
    {
        "system"    => new SystemChatMessage(m.Content ?? string.Empty),
        "tool"      => new ToolChatMessage(m.ToolCallId ?? string.Empty, m.Content ?? string.Empty),
        "assistant" when m.ToolCalls is { Count: > 0 }
            => new AssistantChatMessage(m.ToolCalls.Select(tc =>
                ChatToolCall.CreateFunctionToolCall(
                    tc.Id, tc.FunctionName, BinaryData.FromString(tc.ArgumentsJson)))),
        "assistant" => new AssistantChatMessage(m.Content ?? string.Empty),
        "user" when m.ContentParts is { Count: > 0 } parts
            => new UserChatMessage(parts.Select(MapSdkContentPart)),
        _           => new UserChatMessage(m.Content ?? string.Empty),
    };

    private static ChatMessageContentPart MapSdkContentPart(ConvContentPart p)
    {
        if (p.Kind != "image")
            return ChatMessageContentPart.CreateTextPart(p.Text ?? string.Empty);

        var detail = Enum.TryParse<AiImageDetail>(p.Detail, out var d) ? d : AiImageDetail.Auto;
        var sdkDetail = detail switch
        {
            AiImageDetail.Low  => ChatImageDetailLevel.Low,
            AiImageDetail.High => ChatImageDetailLevel.High,
            _                  => ChatImageDetailLevel.Auto,
        };

        if (p.ImageBase64 is { Length: > 0 })
            return ChatMessageContentPart.CreateImagePart(
                BinaryData.FromBytes(Convert.FromBase64String(p.ImageBase64)),
                p.ImageMediaType ?? "image/jpeg",
                sdkDetail);

        return ChatMessageContentPart.CreateImagePart(new Uri(p.ImageUrl!), sdkDetail);
    }

    private static List<ChatMessage> BuildInitialMessages(string? instructions, string prompt)
    {
        var messages = new List<ChatMessage>();
        if (!string.IsNullOrWhiteSpace(instructions))
            messages.Add(new SystemChatMessage(instructions));
        messages.Add(new UserChatMessage(prompt));
        return messages;
    }

    private static ChatResponseFormat MapResponseFormat(AiResponseFormat fmt) => fmt.Kind switch
    {
        AiResponseFormatKind.JsonObject => ChatResponseFormat.CreateJsonObjectFormat(),

        AiResponseFormatKind.JsonSchema => ChatResponseFormat.CreateJsonSchemaFormat(
            jsonSchemaFormatName: fmt.SchemaName!,
            jsonSchema: BinaryData.FromString(fmt.SchemaJson!),
            jsonSchemaFormatDescription: fmt.SchemaDescription,
            jsonSchemaIsStrict: fmt.Strict ? true : null),

        _ => ChatResponseFormat.CreateTextFormat(),
    };

    // ─── ChatCompletionOptions builder ────────────────────────────────────────

    private ChatCompletionOptions BuildChatOptions(
        string                 model,
        IReadOnlyList<AiTool>? tools,
        float?                 temperature,
        int?                   maxOutputTokens,
        AiToolChoice?          toolChoice     = null,
        long?                  seed           = null,
        AiResponseFormat?      responseFormat = null,
        AiReasoningOptions?    reasoning      = null,
        AiVerbosity?           verbosity      = null,
        AiServiceTier?         serviceTier    = null,
        string?                promptCacheKey = null)
    {
        var opts         = new ChatCompletionOptions();
        var effectiveMax  = maxOutputTokens ?? _options.MaxOutputTokens;
        var effectiveSeed = seed            ?? _options.Seed;

        // Temperature, ragionamento e verbosity dipendono dal modello (AiModelCapabilities): prima
        // temperature partiva sempre, e un gpt-5/gpt-6 dietro questo endpoint rifiutava la richiesta.
        // Per i modelli non OpenAI (Claude, Llama… via OpenRouter) non cambia niente: sono «classici».
        var piano = OpenAiModelCapabilities.For(model).Plan(
            temperature ?? _options.Temperature, reasoning?.EffortLevel, verbosity);
        foreach (var nota in piano.Adjustments)
            _logger?.LogDebug("ChatCompletions {Model}: {Nota}", model, nota);

        if (piano.Temperature is { } temp) opts.Temperature  = temp;
        if (effectiveMax.HasValue)  opts.MaxOutputTokenCount = effectiveMax.Value;
        if (piano.ReasoningEffort is { } effort)
            opts.ReasoningEffortLevel = MapEffort(effort);
        if (effectiveSeed.HasValue)
        {
            // Seed è ancora "for evaluation purposes" nell'SDK OpenAI (stesso trattamento già in uso
            // in Providers.OpenAi/OpenAiResponsesClient.cs per altri membri OPENAI001) — non un bug,
            // una scelta deliberata: la feature esiste ed è quella richiesta (D1.2).
            opts.Seed = effectiveSeed.Value;
        }

        // Trovato indagando D1.1: `AiRequestOptions.
        // ResponseFormat` non veniva MAI letto da questo metodo, né da `CreateResponseAsync` — ogni
        // chiamante che chiede uno schema JSON strict (es. `LlmJudge`) lo otteneva silenziosamente
        // ignorato, senza alcun vincolo strutturale reale imposto dall'API. Causa diretta di un
        // NullReferenceException in `LlmVerdictMapper.TryMap` quando il modello, non vincolato,
        // ometteva "findings" dalla risposta — mai un bug del seed/pinning (verificato riproducendolo
        // anche senza). Stesso pattern già in uso in `Providers.OpenAi/OpenAiResponsesClient.MapResponseFormat`.
        if (responseFormat is not null)
            opts.ResponseFormat = MapResponseFormat(responseFormat);

        if (serviceTier is { } tier)
            opts.ServiceTier = tier switch
            {
                AiServiceTier.Flex    => ChatServiceTier.Flex,
                AiServiceTier.Default => ChatServiceTier.Default,
                _                     => ChatServiceTier.Auto,
            };

        // verbosity e prompt_cache_key non hanno una proprietà tipizzata nell'SDK 2.14: vanno nel JSON.
#pragma warning disable SCME0001
        if (piano.Verbosity is { } v)
            opts.Patch.Set("$.verbosity"u8, v.ToString().ToLowerInvariant());
        if (!string.IsNullOrWhiteSpace(promptCacheKey))
            opts.Patch.Set("$.prompt_cache_key"u8, promptCacheKey);
#pragma warning restore SCME0001

        if (tools is not null)
            foreach (var t in tools.OfType<AiFunctionTool>())
                opts.Tools.Add(MapFunctionTool(t));

        if (toolChoice is not null && opts.Tools.Count > 0)
        {
            opts.ToolChoice = toolChoice.Kind switch
            {
                AiToolChoiceKind.None     => ChatToolChoice.CreateNoneChoice(),
                AiToolChoiceKind.Required => ChatToolChoice.CreateRequiredChoice(),
                AiToolChoiceKind.Function => ChatToolChoice.CreateFunctionChoice(toolChoice.FunctionName!),
                _                         => ChatToolChoice.CreateAutoChoice(),
            };
        }
        else if (toolChoice is not null && opts.Tools.Count == 0)
        {
            _logger?.LogWarning(
                "BuildChatOptions: tool_choice={Kind} requested but tools list is EMPTY — tool_choice will NOT be sent",
                toolChoice.Kind);
        }

        if (_options.ExtraBody is not { Count: > 0 } extra)
            return opts;

        // Tracciabilità (nota utente, D1.2, 2026-08-28): ExtraBody inietta JSON arbitrario nella
        // richiesta al provider — comodo, ma è esattamente il tipo di passerella dove un domani si
        // nasconde un comportamento non documentato. Log a livello Debug di COSA viene iniettato (mai
        // il payload completo — valori come "provider.order" non sono segreti, ma il principio è non
        // loggare a caso): se un giorno un modello si comporta in modo inatteso, questo è il primo
        // punto da controllare prima di sospettare il motore.
        _logger?.LogDebug("BuildChatOptions: ExtraBody applicato con le chiavi top-level {Keys}", string.Join(", ", extra.Keys));

        return ConProprietaAggiuntive(opts, extra);
    }

    /// <summary>
    /// D1.2: <c>ChatCompletionOptions</c> implementa
    /// <see cref="IJsonModel{T}"/> — le proprietà non riconosciute sopravvivono al round-trip
    /// Write→merge→Create (comportamento verificato con un round-trip diretto prima di usarlo qui, non
    /// assunto dalla documentazione). È così che si aggiungono estensioni specifiche di un endpoint
    /// (es. <c>provider</c> di OpenRouter) senza che questo client smetta di essere agnostico
    /// rispetto all'endpoint.
    /// <para>
    /// Cosa ci finisce oggi, e perché (nota utente, 2026-08-28 — tenere aggiornato ad ogni nuovo
    /// consumatore di <see cref="ChatCompletionsProviderOptions.ExtraBody"/>, è l'unico punto dove
    /// tutti convergono prima di uscire verso il provider):
    /// <list type="bullet">
    /// <item><c>provider.order</c> / <c>provider.allow_fallbacks</c> — da
    /// <see cref="GECO.Omni.Providers.OpenRouter.OpenRouterProviderOptions.ProviderOrder"/>/
    /// <c>AllowFallbacks</c>, pinning del provider a valle di OpenRouter (D1.2: isolare la varianza di
    /// routing da quella intrinseca del modello durante una misura di ripetibilità del giudice).</item>
    /// </list>
    /// </para>
    /// </summary>
    private static ChatCompletionOptions ConProprietaAggiuntive(ChatCompletionOptions opts, IReadOnlyDictionary<string, object?> extra)
    {
        var modello = (IJsonModel<ChatCompletionOptions>)opts;
        var scrittoOpts = ModelReaderWriterOptions.Json;
        var baseJson = modello.Write(scrittoOpts);

        var nodo = JsonNode.Parse(baseJson.ToString())!.AsObject();
        foreach (var (chiave, valore) in extra)
            nodo[chiave] = valore is null ? null : JsonSerializer.SerializeToNode(valore);

        return modello.Create(BinaryData.FromString(nodo.ToJsonString()), scrittoOpts)!;
    }

    private static ChatReasoningEffortLevel MapEffort(AiReasoningEffortLevel effort) => effort switch
    {
        AiReasoningEffortLevel.None    => ChatReasoningEffortLevel.None,
        AiReasoningEffortLevel.Minimal => ChatReasoningEffortLevel.Minimal,
        AiReasoningEffortLevel.Low     => ChatReasoningEffortLevel.Low,
        AiReasoningEffortLevel.High    => ChatReasoningEffortLevel.High,
        // L'SDK 2.14 non ha costanti per xhigh e max in Chat Completions: il valore è una stringa estendibile.
        AiReasoningEffortLevel.XHigh   => new ChatReasoningEffortLevel("xhigh"),
        AiReasoningEffortLevel.Max     => new ChatReasoningEffortLevel("max"),
        _                              => ChatReasoningEffortLevel.Medium,
    };

    private static ChatTool MapFunctionTool(AiFunctionTool ft) =>
        ChatTool.CreateFunctionTool(
            functionName:       ft.Name,
            functionDescription: ft.Description,
            functionParameters: ft.ParametersJson != null
                ? BinaryData.FromString(ft.ParametersJson)
                : BinaryData.FromString("{}"));

    // ─── Response mapping ─────────────────────────────────────────────────────

    private static string? ExtractText(ChatCompletion completion) =>
        completion.Content is { Count: > 0 }
            ? string.Concat(completion.Content.Select(p => p.Text ?? string.Empty))
            : null;

    private static IReadOnlyList<AiToolCall> MapToolCalls(ChatCompletion completion) =>
        completion.ToolCalls.Select(tc => new AiToolCall
        {
            FunctionName  = tc.FunctionName,
            CallId        = tc.Id,
            ArgumentsJson = tc.FunctionArguments.ToString(),
        }).ToList();

    private static AiUsage? MapUsage(ChatCompletion completion) =>
        completion.Usage is { } u
            ? new AiUsage
            {
                InputTokens       = u.InputTokenCount,
                OutputTokens      = u.OutputTokenCount,
                CachedInputTokens = u.InputTokenDetails?.CachedTokenCount ?? 0,
                ReasoningTokens   = u.OutputTokenDetails?.ReasoningTokenCount ?? 0,
            }
            : null;

    /// <summary>Consegna al sink il fallimento di una chiamata (senza uso) e restituisce l'eccezione da lanciare.</summary>
    private AiHttpException Fallita(AiHttpException errore, string model, IReadOnlyDictionary<string, string>? metadata, DateTimeOffset inizio)
    {
        AiUsageReporting.Report(_usageSink, AiUsageReporting.Failure(_providerKey, model, errore, metadata, inizio));
        return errore;
    }

    /// <summary>
    /// A risposta arrivata: il record con l'uso (assente se l'endpoint non lo dice: non si stima), il modello effettivo, l'id della risposta
    /// e della richiesta. Il sink parte in modo sincrono, nello stesso flusso della chiamata.
    /// </summary>
    private void ReportSuccess(string model, ChatCompletion c, IReadOnlyDictionary<string, string>? metadata, DateTimeOffset inizio, ClientResult<ChatCompletion> risposta)
    {
        var requestId = risposta.GetRawResponse().Headers.TryGetValue("x-request-id", out var id) ? id : null;
        AiUsageReporting.Report(_usageSink,
            AiUsageReporting.Success(_providerKey, model, c.Model, MapUsage(c), c.Id, requestId, c.ServiceTier?.ToString(), metadata, inizio));
    }

    // ─── Utilities ────────────────────────────────────────────────────────────

    private static string NewResponseId() =>
        "chatcmpl-" + Guid.NewGuid().ToString("N")[..16];

    private static AiRequestOptions CloneOrNew(AiRequestOptions? source) =>
        source is null
            ? new AiRequestOptions()
            : new AiRequestOptions
            {
                Model           = source.Model,
                Instructions    = source.Instructions,
                Temperature     = source.Temperature,
                Seed            = source.Seed,
                MaxOutputTokens = source.MaxOutputTokens,
                Tools           = source.Tools,
                ToolChoice      = source.ToolChoice,
                Reasoning       = source.Reasoning,
                ResponseFormat  = source.ResponseFormat,
                TruncationMode  = source.TruncationMode,
                StoreOutput     = source.StoreOutput,
                Metadata        = source.Metadata,
                Verbosity       = source.Verbosity,
                ServiceTier     = source.ServiceTier,
                PromptCacheKey  = source.PromptCacheKey,
            };

    // ─── Internal POCOs (JSON-serializable conversation history) ──────────────

    private sealed record ConvMessage(
        [property: JsonPropertyName("role")]         string                  Role,
        [property: JsonPropertyName("content")]      string?                 Content      = null,
        [property: JsonPropertyName("toolCallId")]   string?                 ToolCallId   = null,
        [property: JsonPropertyName("toolCalls")]    List<ConvToolCall>?     ToolCalls    = null,
        [property: JsonPropertyName("contentParts")] List<ConvContentPart>?  ContentParts = null);

    private sealed record ConvToolCall(
        [property: JsonPropertyName("id")]            string Id,
        [property: JsonPropertyName("functionName")]  string FunctionName,
        [property: JsonPropertyName("argumentsJson")] string ArgumentsJson);

    // Parte di contenuto multimodale (testo o immagine), serializzabile nella cronologia JSON
    // conservata in _convStore — specchio minimale di AiContentPart, non riusabile direttamente
    // perché AiContentPart vive in Abstractions e non serve un round-trip lì.
    private sealed record ConvContentPart(
        [property: JsonPropertyName("kind")]           string  Kind,
        [property: JsonPropertyName("text")]           string? Text           = null,
        [property: JsonPropertyName("imageUrl")]        string? ImageUrl       = null,
        [property: JsonPropertyName("imageBase64")]     string? ImageBase64    = null,
        [property: JsonPropertyName("imageMediaType")]  string? ImageMediaType = null,
        [property: JsonPropertyName("detail")]          string? Detail         = null);
}
