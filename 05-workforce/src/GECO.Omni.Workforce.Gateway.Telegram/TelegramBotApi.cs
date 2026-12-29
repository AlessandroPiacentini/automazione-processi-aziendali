using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GECO.Omni.Workforce.Gateway.Telegram;

/// <summary>Il Bot API ha risposto con un errore (il testo non contiene mai il token).</summary>
public sealed class TelegramApiException : Exception
{
    /// <summary>Crea l'eccezione.</summary>
    public TelegramApiException(string method, int code, string description) : base($"Telegram {method}: {code} {description}")
    {
        Method = method;
        Code = code;
        Description = description;
    }

    /// <summary>Metodo chiamato.</summary>
    public string Method { get; }

    /// <summary>Codice dell'errore.</summary>
    public int Code { get; }

    /// <summary>Descrizione di Telegram.</summary>
    public string Description { get; }
}

/// <summary>
/// Il client minimo della Telegram Bot API di cui Workforce ha bisogno: <c>getUpdates</c> (long polling), <c>sendMessage</c> con tastiera inline,
/// <c>editMessageText</c>, <c>answerCallbackQuery</c>, <c>getFile</c> e download. Il token sta nel percorso dell'URL: <b>mai</b> in un messaggio
/// d'errore, in un log o in un'eccezione (il client rimuove l'URL da ciò che lascia uscire).
/// </summary>
public sealed class TelegramBotApi
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly string _token;
    private readonly Uri _baseAddress;

    /// <summary>Crea il client.</summary>
    /// <param name="http">Client HTTP (il timeout lo gestisce il chiamante: il long polling dura decine di secondi).</param>
    /// <param name="botToken">Token del bot (segreto).</param>
    /// <param name="baseAddress">Radice dell'API (default <c>https://api.telegram.org</c>; i test usano un server locale).</param>
    public TelegramBotApi(HttpClient http, string botToken, Uri? baseAddress = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        ArgumentException.ThrowIfNullOrWhiteSpace(botToken);
        _token = botToken;
        _baseAddress = baseAddress ?? new Uri("https://api.telegram.org");
    }

    /// <summary>Elenca gli aggiornamenti dopo <paramref name="offset"/> (attende fino a <paramref name="timeoutSeconds"/> se non ce ne sono).</summary>
    public async Task<IReadOnlyList<JsonElement>> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken ct)
    {
        var result = await CallAsync("getUpdates", new JsonObject { ["offset"] = offset, ["timeout"] = timeoutSeconds, ["allowed_updates"] = new JsonArray("message", "callback_query") }, ct).ConfigureAwait(false);
        return result.ValueKind == JsonValueKind.Array ? [.. result.EnumerateArray().Select(e => e.Clone())] : [];
    }

    /// <summary>Invia un messaggio di testo semplice (nessun <c>parse_mode</c>: il testo degli agenti non è interpretato).</summary>
    public async Task<long> SendMessageAsync(long chatId, string text, IReadOnlyList<IReadOnlyList<ChannelButton>> buttons, bool silent, long? replyTo, bool forceReply, CancellationToken ct)
    {
        var body = new JsonObject { ["chat_id"] = chatId, ["text"] = text, ["disable_notification"] = silent, ["disable_web_page_preview"] = true };
        if (replyTo is { } r)
        {
            body["reply_parameters"] = new JsonObject { ["message_id"] = r, ["allow_sending_without_reply"] = true };
        }
        if (buttons.Count > 0)
            body["reply_markup"] = Keyboard(buttons);
        else if (forceReply)
            body["reply_markup"] = new JsonObject { ["force_reply"] = true, ["selective"] = true };

        var message = await CallAsync("sendMessage", body, ct).ConfigureAwait(false);
        return message.GetProperty("message_id").GetInt64();
    }

    /// <summary>Cambia il testo di un messaggio e ne toglie i pulsanti. «Non modificato» e «non trovato» non sono errori.</summary>
    public async Task EditMessageTextAsync(long chatId, long messageId, string text, CancellationToken ct)
    {
        try
        {
            await CallAsync("editMessageText", new JsonObject
            {
                ["chat_id"] = chatId,
                ["message_id"] = messageId,
                ["text"] = text,
                ["disable_web_page_preview"] = true,
                ["reply_markup"] = new JsonObject { ["inline_keyboard"] = new JsonArray() },
            }, ct).ConfigureAwait(false);
        }
        catch (TelegramApiException ex) when (ex.Code == 400 && (ex.Description.Contains("message is not modified", StringComparison.OrdinalIgnoreCase) || ex.Description.Contains("message to edit not found", StringComparison.OrdinalIgnoreCase)))
        {
            // già così, o il messaggio è stato cancellato: niente da fare
        }
    }

    /// <summary>Risponde a un clic su un pulsante (toglie lo stato di caricamento sul client).</summary>
    public async Task AnswerCallbackQueryAsync(string callbackId, string text, CancellationToken ct)
    {
        try
        {
            await CallAsync("answerCallbackQuery", new JsonObject { ["callback_query_id"] = callbackId, ["text"] = text.Length > 190 ? text[..190] : text }, ct).ConfigureAwait(false);
        }
        catch (TelegramApiException ex) when (ex.Code == 400)
        {
            // il clic è troppo vecchio per ricevere una risposta: già gestito comunque
        }
    }

    /// <summary>Scarica un file (es. un vocale) per <c>file_id</c>.</summary>
    public async Task<(Stream Content, string MimeType)> DownloadFileAsync(string fileId, long maxBytes, CancellationToken ct)
    {
        var info = await CallAsync("getFile", new JsonObject { ["file_id"] = fileId }, ct).ConfigureAwait(false);
        var path = info.TryGetProperty("file_path", out var p) ? p.GetString() : null;
        if (string.IsNullOrWhiteSpace(path) || path.Contains("..", StringComparison.Ordinal))
            throw new TelegramApiException("getFile", 0, "percorso del file non valido");
        if (info.TryGetProperty("file_size", out var size) && size.GetInt64() > maxBytes)
            throw new TelegramApiException("getFile", 0, "file troppo grande");

        var uri = new Uri(_baseAddress, $"/file/bot{_token}/{path}");
        try
        {
            using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new TelegramApiException("download", (int)response.StatusCode, "download fallito");
            var memory = new MemoryStream();
            await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var buffer = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                if (memory.Length + read > maxBytes)
                    throw new TelegramApiException("download", 0, "file troppo grande");
                memory.Write(buffer, 0, read);
            }
            memory.Position = 0;
            return (memory, response.Content.Headers.ContentType?.MediaType ?? "audio/ogg");
        }
        catch (HttpRequestException ex)
        {
            throw new TelegramApiException("download", 0, ex.HttpRequestError.ToString());
        }
    }

    private static JsonObject Keyboard(IReadOnlyList<IReadOnlyList<ChannelButton>> rows)
    {
        var keyboard = new JsonArray();
        foreach (var row in rows)
        {
            var r = new JsonArray();
            foreach (var b in row)
                r.Add(new JsonObject { ["text"] = b.Label, ["callback_data"] = b.Data });
            keyboard.Add(r);
        }
        return new JsonObject { ["inline_keyboard"] = keyboard };
    }

    private async Task<JsonElement> CallAsync(string method, JsonObject body, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var response = await _http.PostAsJsonAsync(new Uri(_baseAddress, $"/bot{_token}/{method}"), body, Json, ct).ConfigureAwait(false);
                var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                JsonElement root;
                try
                {
                    root = JsonDocument.Parse(text).RootElement.Clone();
                }
                catch (JsonException)
                {
                    throw new TelegramApiException(method, (int)response.StatusCode, "risposta non valida");
                }

                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
                    return root.GetProperty("result");

                var code = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error_code", out var c) && c.TryGetInt32(out var ci) ? ci : (int)response.StatusCode;
                var description = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("description", out var d) ? d.GetString() ?? string.Empty : string.Empty;
                if (code == 429 && attempt == 0 && root.TryGetProperty("parameters", out var prm) && prm.TryGetProperty("retry_after", out var ra) && ra.TryGetInt32(out var seconds) && seconds is > 0 and <= 30)
                {
                    await Task.Delay(TimeSpan.FromSeconds(seconds), ct).ConfigureAwait(false);
                    continue;
                }
                throw new TelegramApiException(method, code, description.Replace(_token, "***", StringComparison.Ordinal));
            }
            catch (HttpRequestException ex)
            {
                // il messaggio di HttpRequestException può contenere l'URL, cioè il token
                throw new TelegramApiException(method, ex.StatusCode is { } s ? (int)s : (int)HttpStatusCode.ServiceUnavailable, ex.HttpRequestError.ToString());
            }
        }
    }
}
