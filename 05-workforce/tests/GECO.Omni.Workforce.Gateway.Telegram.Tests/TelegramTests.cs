using System.Text.Json;
using System.Text.Json.Nodes;
using GECO.Omni.Workforce.Gateway.Telegram;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace GECO.Omni.Workforce.Gateway.Telegram.Tests;

/// <summary>Un finto server della Bot API.</summary>
internal sealed class FakeTelegram : IAsyncDisposable
{
    public const string Token = "123456:SEGRETISSIMO-token-del-bot-di-prova";
    private readonly WebApplication _app;
    private int _messageId = 100;

    public List<(string Method, JsonObject Body)> Calls { get; } = [];
    public Queue<JsonElement> Updates { get; } = new();
    public Func<string, JsonObject, (int Status, string Json)?>? Override { get; set; }
    public byte[] FileBytes { get; set; } = [1, 2, 3, 4];
    public int FileDownloads;
    public Uri BaseAddress { get; private set; } = null!;

    private FakeTelegram(WebApplication app) => _app = app;

    public static async Task<FakeTelegram> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        var fake = new FakeTelegram(app);

        app.MapPost("/{**rest}", async (string rest, HttpRequest request) =>
        {
            // il token contiene «:», che il routing a parametri non digerisce: si legge il percorso a mano
            var parts = rest.Split('/', 2);
            var token = parts[0].StartsWith("bot", StringComparison.Ordinal) ? parts[0][3..] : parts[0];
            var method = parts.Length > 1 ? parts[1] : string.Empty;
            if (token != Token)
                return Results.Content("""{"ok":false,"error_code":401,"description":"Unauthorized"}""", "application/json", statusCode: 401);
            var body = (JsonObject)(await JsonNode.ParseAsync(request.Body))!;
            lock (fake.Calls) fake.Calls.Add((method, body));
            if (fake.Override?.Invoke(method, body) is { } forced)
                return Results.Content(forced.Json, "application/json", statusCode: forced.Status);

            return method switch
            {
                "sendMessage" => Results.Json(new { ok = true, result = new { message_id = Interlocked.Increment(ref fake._messageId) } }),
                "getUpdates" => Results.Content(fake.TakeUpdates(), "application/json"),
                "getFile" => Results.Json(new { ok = true, result = new { file_id = "f", file_path = "voice/file_1.oga", file_size = fake.FileBytes.Length } }),
                _ => Results.Json(new { ok = true, result = true }),
            };
        });
        app.MapGet("/file/{**rest}", (string rest) =>
        {
            var parts = rest.Split('/', 2);
            var token = parts[0].StartsWith("bot", StringComparison.Ordinal) ? parts[0][3..] : parts[0];
            Interlocked.Increment(ref fake.FileDownloads);
            return token == Token ? Results.File(fake.FileBytes, "audio/ogg") : Results.StatusCode(404);
        });

        await app.StartAsync();
        var address = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
            .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.First();
        fake.BaseAddress = new Uri(address);
        return fake;
    }

    private string TakeUpdates()
    {
        lock (Updates)
        {
            var list = new List<JsonElement>();
            while (Updates.Count > 0)
                list.Add(Updates.Dequeue());
            return "{\"ok\":true,\"result\":[" + string.Join(",", list.Select(u => u.GetRawText())) + "]}";
        }
    }

    public void Enqueue(string updateJson)
    {
        lock (Updates) Updates.Enqueue(JsonDocument.Parse(updateJson).RootElement.Clone());
    }

    public TelegramBotApi Api(HttpClient? http = null) => new(http ?? new HttpClient(), Token, BaseAddress);

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

internal sealed class RecordingHandler : IInboundHandler
{
    public List<InboundEvent> Events { get; } = [];
    public Func<InboundEvent, Exception?>? Throw { get; set; }

    public ValueTask HandleAsync(InboundEvent inbound, CancellationToken ct = default)
    {
        lock (Events) Events.Add(inbound);
        if (Throw?.Invoke(inbound) is { } ex)
            throw ex;
        return ValueTask.CompletedTask;
    }
}

internal sealed class RecordingChannel : IUserChannel
{
    public List<OutboundMessage> Sent { get; } = [];
    public ValueTask<string> SendAsync(OutboundMessage message, CancellationToken ct = default) { Sent.Add(message); return ValueTask.FromResult("1"); }
    public ValueTask CloseAsync(string channelMessageId, string newText, CancellationToken ct = default) => ValueTask.CompletedTask;
    public ValueTask AcknowledgeAsync(string callbackId, string text, CancellationToken ct = default) => ValueTask.CompletedTask;
}

internal sealed class FakeVoice(string? transcript) : IVoiceTranscriber
{
    public int Calls;
    public string? MimeSeen;
    public int BytesSeen;

    public async ValueTask<string?> TranscribeAsync(Stream audio, string mimeType, CancellationToken ct = default)
    {
        Calls++;
        MimeSeen = mimeType;
        using var ms = new MemoryStream();
        await audio.CopyToAsync(ms, ct);
        BytesSeen = (int)ms.Length;
        return transcript;
    }
}

public sealed class TelegramTests : IDisposable
{
    private const long Ceo = 4242;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-tg-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    private static string Msg(long updateId, long from, string text, long chat = Ceo, string chatType = "private", long? replyTo = null)
    {
        var message = new JsonObject
        {
            ["message_id"] = updateId + 1000,
            ["from"] = new JsonObject { ["id"] = from },
            ["chat"] = new JsonObject { ["id"] = chat, ["type"] = chatType },
            ["text"] = text,
        };
        if (replyTo is { } r)
            message["reply_to_message"] = new JsonObject { ["message_id"] = r };
        return new JsonObject { ["update_id"] = updateId, ["message"] = message }.ToJsonString();
    }

    private static string Voice(long updateId, long from, int duration = 5, string chatType = "private") =>
        new JsonObject
        {
            ["update_id"] = updateId,
            ["message"] = new JsonObject
            {
                ["message_id"] = updateId + 1000,
                ["from"] = new JsonObject { ["id"] = from },
                ["chat"] = new JsonObject { ["id"] = from, ["type"] = chatType },
                ["voice"] = new JsonObject { ["file_id"] = "f", ["duration"] = duration, ["mime_type"] = "audio/ogg" },
            },
        }.ToJsonString();

    private static string Callback(long updateId, long from, string id, string data, long messageId, string chatType = "private") =>
        new JsonObject
        {
            ["update_id"] = updateId,
            ["callback_query"] = new JsonObject { ["id"] = id, ["from"] = new JsonObject { ["id"] = from }, ["data"] = data, ["message"] = new JsonObject { ["message_id"] = messageId, ["chat"] = new JsonObject { ["id"] = from, ["type"] = chatType } } },
        }.ToJsonString();

    // ───────────── API ─────────────

    [Fact]
    public async Task L_invio_e_testo_semplice_con_tastiera_inline_e_restituisce_l_id_del_messaggio()
    {
        await using var tg = await FakeTelegram.StartAsync();
        var channel = new TelegramUserChannel(tg.Api(), Ceo);

        var id = await channel.SendAsync(new OutboundMessage("Sposto la call? <b>sì</b>", [[new ChannelButton("✅", "ap:thr_1:y"), new ChannelButton("❌", "ap:thr_1:n")]], Silent: true));

        Assert.Equal("101", id);
        var (method, body) = Assert.Single(tg.Calls);
        Assert.Equal("sendMessage", method);
        Assert.Equal(Ceo, body["chat_id"]!.GetValue<long>());
        Assert.Equal("Sposto la call? <b>sì</b>", body["text"]!.GetValue<string>());
        Assert.Null(body["parse_mode"]); // il testo degli agenti non viene mai interpretato come markup
        Assert.True(body["disable_notification"]!.GetValue<bool>());
        var row = body["reply_markup"]!["inline_keyboard"]![0]!.AsArray();
        Assert.Equal("ap:thr_1:y", row[0]!["callback_data"]!.GetValue<string>());
        Assert.Equal("❌", row[1]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task Il_reply_forzato_e_la_risposta_a_un_messaggio_si_esprimono_come_telegram_li_vuole()
    {
        await using var tg = await FakeTelegram.StartAsync();
        var channel = new TelegramUserChannel(tg.Api(), Ceo);

        await channel.SendAsync(new OutboundMessage("Scrivi la correzione", [], ReplyToChannelMessageId: "77", ForceReply: true));

        var body = tg.Calls.Single().Body;
        Assert.True(body["reply_markup"]!["force_reply"]!.GetValue<bool>());
        Assert.Equal(77, body["reply_parameters"]!["message_id"]!.GetValue<long>());
        Assert.True(body["reply_parameters"]!["allow_sending_without_reply"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Chiudere_un_messaggio_cambia_il_testo_e_toglie_la_tastiera_e_i_casi_innocui_non_sono_errori()
    {
        await using var tg = await FakeTelegram.StartAsync();
        var channel = new TelegramUserChannel(tg.Api(), Ceo);

        await channel.CloseAsync("55", "✅ Approvata");
        var body = tg.Calls.Single().Body;
        Assert.Equal("editMessageText", tg.Calls.Single().Method);
        Assert.Equal(55, body["message_id"]!.GetValue<long>());
        Assert.Empty(body["reply_markup"]!["inline_keyboard"]!.AsArray());

        tg.Override = (m, _) => (400, """{"ok":false,"error_code":400,"description":"Bad Request: message is not modified"}""");
        await channel.CloseAsync("55", "✅ Approvata");
        tg.Override = (m, _) => (400, """{"ok":false,"error_code":400,"description":"Bad Request: message to edit not found"}""");
        await channel.CloseAsync("55", "x");
        await channel.CloseAsync("non-un-numero", "x"); // id sconosciuto: ignorato

        tg.Override = (m, _) => (400, """{"ok":false,"error_code":400,"description":"Bad Request: chat not found"}""");
        await Assert.ThrowsAsync<TelegramApiException>(async () => await channel.CloseAsync("55", "x"));
    }

    [Fact]
    public async Task Rispondere_a_un_clic_troppo_vecchio_non_e_un_errore()
    {
        await using var tg = await FakeTelegram.StartAsync();
        var channel = new TelegramUserChannel(tg.Api(), Ceo);
        await channel.AcknowledgeAsync("cb1", "Approvata ✅");
        Assert.Equal("cb1", tg.Calls.Single().Body["callback_query_id"]!.GetValue<string>());

        tg.Override = (_, _) => (400, """{"ok":false,"error_code":400,"description":"query is too old"}""");
        await channel.AcknowledgeAsync("cb2", "x");
    }

    [Fact]
    public async Task Un_testo_troppo_lungo_viene_accorciato_al_limite_di_telegram()
    {
        await using var tg = await FakeTelegram.StartAsync();
        await new TelegramUserChannel(tg.Api(), Ceo).SendAsync(OutboundMessage.Plain(new string('x', 6000)));
        Assert.True(tg.Calls.Single().Body["text"]!.GetValue<string>().Length <= 4000);
    }

    [Fact]
    public async Task Gli_errori_non_lasciano_uscire_il_token_ne_con_una_risposta_ne_con_il_server_spento()
    {
        var tg = await FakeTelegram.StartAsync();
        tg.Override = (_, _) => (400, "{\"ok\":false,\"error_code\":400,\"description\":\"qualcosa con " + FakeTelegram.Token + " dentro\"}");
        var channel = new TelegramUserChannel(tg.Api(), Ceo);

        var ex1 = await Assert.ThrowsAsync<TelegramApiException>(async () => await channel.SendAsync(OutboundMessage.Plain("x")));
        Assert.DoesNotContain(FakeTelegram.Token, ex1.Message, StringComparison.Ordinal);
        Assert.Equal(400, ex1.Code);

        await tg.DisposeAsync();
        var ex2 = await Assert.ThrowsAsync<TelegramApiException>(async () => await channel.SendAsync(OutboundMessage.Plain("x")));
        Assert.DoesNotContain(FakeTelegram.Token, ex2.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SEGRETISSIMO", ex2.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_token_sbagliato_e_un_errore_401_senza_il_token()
    {
        await using var tg = await FakeTelegram.StartAsync();
        var api = new TelegramBotApi(new HttpClient(), "999:TOKEN-SBAGLIATO", tg.BaseAddress);
        var ex = await Assert.ThrowsAsync<TelegramApiException>(async () => await new TelegramUserChannel(api, Ceo).SendAsync(OutboundMessage.Plain("x")));
        Assert.Equal(401, ex.Code);
        Assert.DoesNotContain("TOKEN-SBAGLIATO", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_limite_di_frequenza_si_riprova_una_volta()
    {
        await using var tg = await FakeTelegram.StartAsync();
        var calls = 0;
        tg.Override = (m, _) => m == "sendMessage" && Interlocked.Increment(ref calls) == 1
            ? (429, """{"ok":false,"error_code":429,"description":"Too Many Requests","parameters":{"retry_after":1}}""")
            : null;

        var id = await new TelegramUserChannel(tg.Api(), Ceo).SendAsync(OutboundMessage.Plain("x"));

        Assert.NotEmpty(id);
        Assert.Equal(2, tg.Calls.Count(c => c.Method == "sendMessage"));
    }

    // ───────────── poller ─────────────

    private (TelegramPoller Poller, RecordingHandler Handler, RecordingChannel Channel) NewPoller(FakeTelegram tg, IVoiceTranscriber? voice = null, string? offsetFile = null, TelegramPollerOptions? options = null)
    {
        var handler = new RecordingHandler();
        var channel = new RecordingChannel();
        var poller = new TelegramPoller(tg.Api(), handler, channel, Ceo, voice, options ?? new TelegramPollerOptions { PollTimeoutSeconds = 0, OffsetFile = offsetFile });
        return (poller, handler, channel);
    }

    [Fact]
    public async Task Testo_reply_e_pulsanti_arrivano_al_gateway_con_il_mittente_reale()
    {
        await using var tg = await FakeTelegram.StartAsync();
        tg.Enqueue(Msg(1, Ceo, "sposta la call"));
        tg.Enqueue(Msg(2, Ceo, "alle 16", replyTo: 555));
        tg.Enqueue(Callback(3, Ceo, "cb9", "ap:thr_1:y", 777));
        var (poller, handler, _) = NewPoller(tg);

        Assert.Equal(3, await poller.PollOnceAsync(CancellationToken.None));

        var text = Assert.IsType<InboundText>(handler.Events[0]);
        Assert.Equal((Ceo.ToString(), "1001", "sposta la call", (string?)null), (text.ChannelUserId, text.ChannelMessageId, text.Text, text.ReplyToChannelMessageId));
        Assert.Equal("555", Assert.IsType<InboundText>(handler.Events[1]).ReplyToChannelMessageId);
        var click = Assert.IsType<InboundCallback>(handler.Events[2]);
        Assert.Equal(("cb9", "777", "ap:thr_1:y", Ceo.ToString()), (click.CallbackId, click.ChannelMessageId, click.Data, click.ChannelUserId));
    }

    [Fact]
    public async Task Gli_altri_utenti_e_tutto_cio_che_non_e_la_chat_privata_arrivano_marcati_cosi_il_gateway_li_scarta_e_li_segnala()
    {
        await using var tg = await FakeTelegram.StartAsync();
        tg.Enqueue(Msg(1, 999, "ciao bot"));
        tg.Enqueue(Msg(2, Ceo, "in un gruppo", chat: -100123, chatType: "supergroup"));
        var (poller, handler, _) = NewPoller(tg);

        await poller.PollOnceAsync(CancellationToken.None);

        Assert.Equal("999", Assert.IsType<InboundText>(handler.Events[0]).ChannelUserId);
        // anche con l'id del CEO: da un gruppo i message_id sono di un'altra chat e potrebbero collidere con quelli della chat privata
        Assert.NotEqual(Ceo.ToString(), Assert.IsType<InboundText>(handler.Events[1]).ChannelUserId);
        Assert.StartsWith("fuori-dalla-chat-privata:", Assert.IsType<InboundText>(handler.Events[1]).ChannelUserId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_pulsante_premuto_in_un_gruppo_non_arriva_come_azione_del_ceo()
    {
        await using var tg = await FakeTelegram.StartAsync();
        tg.Enqueue(Callback(1, Ceo, "cb1", "ap:thr_1:y", 5, chatType: "supergroup"));
        var (poller, handler, _) = NewPoller(tg);

        await poller.PollOnceAsync(CancellationToken.None);

        var click = Assert.IsType<InboundCallback>(Assert.Single(handler.Events));
        Assert.StartsWith("fuori-dalla-chat-privata:", click.ChannelUserId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task L_offset_avanza_si_salva_e_dopo_il_riavvio_non_si_rileggono_i_messaggi_trattati()
    {
        await using var tg = await FakeTelegram.StartAsync();
        var file = Path.Combine(_dir, "offset.txt");
        tg.Enqueue(Msg(10, Ceo, "uno"));
        tg.Enqueue(Msg(11, Ceo, "due"));
        var (first, _, _) = NewPoller(tg, offsetFile: file);
        await first.PollOnceAsync(CancellationToken.None);
        Assert.Equal("12", File.ReadAllText(file));

        var (second, _, _) = NewPoller(tg, offsetFile: file);
        await second.PollOnceAsync(CancellationToken.None);

        Assert.Equal(12, tg.Calls.Where(c => c.Method == "getUpdates").Last().Body["offset"]!.GetValue<long>());
    }

    [Fact]
    public async Task Un_aggiornamento_che_il_gateway_non_riesce_a_trattare_non_blocca_la_coda()
    {
        await using var tg = await FakeTelegram.StartAsync();
        tg.Enqueue(Msg(1, Ceo, "rompi"));
        tg.Enqueue(Msg(2, Ceo, "ok"));
        var (poller, handler, _) = NewPoller(tg);
        handler.Throw = e => e is InboundText { Text: "rompi" } ? new InvalidOperationException("boom") : null;

        await poller.PollOnceAsync(CancellationToken.None);

        Assert.Equal(2, handler.Events.Count);
    }

    [Fact]
    public async Task Il_loop_regge_un_errore_di_rete_e_si_ferma_quando_gli_si_dice()
    {
        var tg = await FakeTelegram.StartAsync();
        var (poller, handler, _) = NewPoller(tg, options: new TelegramPollerOptions { PollTimeoutSeconds = 0, ErrorBackoff = TimeSpan.FromMilliseconds(20) });
        await tg.DisposeAsync(); // il server non c'è: ogni giro fallisce
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        await poller.RunAsync(cts.Token); // non lancia, torna all'annullamento

        Assert.Empty(handler.Events);
    }

    // ───────────── vocali ─────────────

    [Fact]
    public async Task Il_vocale_del_ceo_si_scarica_si_trascrive_e_arriva_come_testo()
    {
        await using var tg = await FakeTelegram.StartAsync();
        tg.Enqueue(Voice(1, Ceo));
        var voice = new FakeVoice("  sposta la call alle quattro  ");
        var (poller, handler, _) = NewPoller(tg, voice);

        await poller.PollOnceAsync(CancellationToken.None);

        var text = Assert.IsType<InboundText>(Assert.Single(handler.Events));
        Assert.Equal("sposta la call alle quattro", text.Text);
        Assert.True(text.FromVoice);
        Assert.Equal(4, voice.BytesSeen);
        Assert.Equal("audio/ogg", voice.MimeSeen);
    }

    [Fact]
    public async Task Il_vocale_di_un_altro_o_da_un_gruppo_non_si_scarica_ne_si_trascrive()
    {
        await using var tg = await FakeTelegram.StartAsync();
        tg.Enqueue(Voice(1, 999));
        tg.Enqueue(Voice(2, Ceo, chatType: "group"));
        var voice = new FakeVoice("non deve succedere");
        var (poller, handler, _) = NewPoller(tg, voice);

        await poller.PollOnceAsync(CancellationToken.None);

        Assert.Equal(0, tg.FileDownloads);
        Assert.Equal(0, voice.Calls);
        Assert.Equal("999", Assert.IsType<InboundText>(handler.Events[0]).ChannelUserId);
        Assert.False(Assert.IsType<InboundText>(handler.Events[0]).FromVoice);
    }

    [Theory]
    [InlineData(null, 5, "riuscito a capire")]
    [InlineData("   ", 5, "riuscito a capire")]
    [InlineData("testo", 999, "troppo lungo")]
    public async Task Un_vocale_non_comprensibile_o_troppo_lungo_si_dice_al_ceo_senza_inventare_un_testo(string? transcript, int duration, string expected)
    {
        await using var tg = await FakeTelegram.StartAsync();
        tg.Enqueue(Voice(1, Ceo, duration));
        var (poller, handler, channel) = NewPoller(tg, new FakeVoice(transcript));

        await poller.PollOnceAsync(CancellationToken.None);

        Assert.Empty(handler.Events);
        Assert.Contains(expected, Assert.Single(channel.Sent).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Senza_trascrittore_il_ceo_lo_sa_e_un_vocale_enorme_non_si_scarica()
    {
        await using var tg = await FakeTelegram.StartAsync();
        tg.Enqueue(Voice(1, Ceo));
        var (noVoice, handler, channel) = NewPoller(tg);
        await noVoice.PollOnceAsync(CancellationToken.None);
        Assert.Empty(handler.Events);
        Assert.Contains("non sono ancora attivi", Assert.Single(channel.Sent).Text, StringComparison.Ordinal);

        tg.FileBytes = new byte[2048];
        tg.Enqueue(Voice(2, Ceo));
        var voice = new FakeVoice("x");
        var (small, handler2, channel2) = NewPoller(tg, voice, options: new TelegramPollerOptions { PollTimeoutSeconds = 0, MaxVoiceBytes = 1024 });
        await small.PollOnceAsync(CancellationToken.None);
        Assert.Equal(0, voice.Calls);
        Assert.Empty(handler2.Events);
        Assert.Contains("riuscito a capire", Assert.Single(channel2.Sent).Text, StringComparison.Ordinal);
    }
}
