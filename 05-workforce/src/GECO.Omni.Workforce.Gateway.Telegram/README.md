# Workforce.Gateway.Telegram

Il collegamento con Telegram.

- [TelegramPoller.cs](TelegramPoller.cs): legge i messaggi in *long polling*, cioè chiedendoli a Telegram, senza aprire porte. Ascolta un solo ID utente.
- [TelegramUserChannel.cs](TelegramUserChannel.cs): invia messaggi e pulsanti.
- [TelegramBotApi.cs](TelegramBotApi.cs): chiamate HTTP. Il token fa parte dell'indirizzo, quindi non compare mai in errori o log.

I vocali sono trascritti in locale dal control plane, con ffmpeg e Whisper.
