using System.Globalization;

namespace GECO.Omni.Workforce.Gateway.Telegram;

/// <summary>
/// <see cref="IUserChannel"/> su Telegram: un solo interlocutore, la chat privata del CEO (il suo id utente coincide con l'id della chat
/// privata). L'id di un messaggio sul canale è il <c>message_id</c> di Telegram.
/// </summary>
public sealed class TelegramUserChannel : IUserChannel
{
    private readonly TelegramBotApi _api;
    private readonly long _chatId;

    /// <summary>Crea il canale verso la chat del CEO.</summary>
    public TelegramUserChannel(TelegramBotApi api, long ceoChatId)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _chatId = ceoChatId;
    }

    /// <inheritdoc />
    public async ValueTask<string> SendAsync(OutboundMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        long? replyTo = long.TryParse(message.ReplyToChannelMessageId, NumberStyles.None, CultureInfo.InvariantCulture, out var r) ? r : null;
        var id = await _api.SendMessageAsync(_chatId, Limit(message.Text), message.Buttons, message.Silent, replyTo, message.ForceReply, ct).ConfigureAwait(false);
        return id.ToString(CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    public async ValueTask CloseAsync(string channelMessageId, string newText, CancellationToken ct = default)
    {
        if (!long.TryParse(channelMessageId, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            return;
        await _api.EditMessageTextAsync(_chatId, id, Limit(newText), ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask AcknowledgeAsync(string callbackId, string text, CancellationToken ct = default) =>
        await _api.AnswerCallbackQueryAsync(callbackId, text, ct).ConfigureAwait(false);

    /// <summary>Telegram accetta fino a 4096 caratteri per messaggio.</summary>
    private static string Limit(string text) => text.Length <= 4000 ? text : text[..3999] + "…";
}
