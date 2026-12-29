using System.Diagnostics;
using GECO.Omni.Audio.Abstractions;
using GECO.Omni.Audio.Abstractions.Models;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>
/// Vocali di Telegram (OGG/Opus) → testo: <c>ffmpeg</c> converte in WAV 16 kHz mono, Whisper locale trascrive
/// (<c>GECO.Omni.Audio.Whisper</c>). Tutto sulla macchina: l'audio del CEO non esce. L'output di <c>ffmpeg</c> ha un tetto, il processo
/// un timeout, e nessun errore mostra il contenuto dell'audio.
/// </summary>
internal sealed class WhisperVoiceTranscriber : IVoiceTranscriber
{
    private const int MaxWavBytes = 40 * 1024 * 1024;
    private static readonly TimeSpan ConversionTimeout = TimeSpan.FromSeconds(60);

    private readonly IAudioTranscriber _whisper;
    private readonly string _ffmpeg;
    private readonly string _language;
    private readonly ILogger? _logger;

    public WhisperVoiceTranscriber(IAudioTranscriber whisper, string ffmpegPath, string language, ILogger? logger = null)
    {
        _whisper = whisper;
        _ffmpeg = ffmpegPath;
        _language = language;
        _logger = logger;
    }

    public async ValueTask<string?> TranscribeAsync(Stream audio, string mimeType, CancellationToken ct = default)
    {
        using var wav = await ConvertAsync(audio, ct).ConfigureAwait(false);
        if (wav is null)
            return null;
        var result = await _whisper.TranscribeAsync(wav, new TranscriptionOptions { Language = _language }, ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(result.Text) ? null : result.Text.Trim();
    }

    private async Task<MemoryStream?> ConvertAsync(Stream input, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(_ffmpeg)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in new[] { "-hide_banner", "-loglevel", "error", "-i", "pipe:0", "-ar", "16000", "-ac", "1", "-f", "wav", "pipe:1" })
            psi.ArgumentList.Add(a);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg non è partito.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ConversionTimeout);
        try
        {
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            var feed = Task.Run(async () =>
            {
                try
                {
                    await input.CopyToAsync(process.StandardInput.BaseStream, timeout.Token).ConfigureAwait(false);
                }
                finally
                {
                    process.StandardInput.Close();
                }
            }, timeout.Token);

            var output = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await process.StandardOutput.BaseStream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
            {
                if (output.Length + read > MaxWavBytes)
                    throw new InvalidOperationException("Audio convertito troppo grande.");
                output.Write(buffer, 0, read);
            }
            await feed.ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            _ = await errors.ConfigureAwait(false);

            if (process.ExitCode != 0 || output.Length == 0)
            {
                _logger?.LogWarning("ffmpeg ha restituito il codice {Code}", process.ExitCode);
                return null;
            }
            // ffmpeg scrive su una pipe senza poter tornare indietro: l'intestazione dichiara una lunghezza «sconosciuta» (0xFFFFFFFF) che il decodificatore non sa leggere.
            FixStreamedWavHeader(output.GetBuffer().AsSpan(0, (int)output.Length));
            output.Position = 0;
            return output;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            _logger?.LogWarning("Conversione del vocale fallita: {Error}", ex.GetType().Name);
            return null;
        }
    }

    /// <summary>
    /// Imposta nell'intestazione di un WAV scritto in streaming le lunghezze vere (RIFF e chunk <c>data</c>), al posto di <c>0xFFFFFFFF</c>. Un file senza intestazione WAV, o già
    /// con lunghezze coerenti, resta com'è.
    /// </summary>
    internal static void FixStreamedWavHeader(Span<byte> wav)
    {
        if (wav.Length < 44 || !wav[..4].SequenceEqual("RIFF"u8) || !wav.Slice(8, 4).SequenceEqual("WAVE"u8))
            return;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(wav.Slice(4, 4), (uint)(wav.Length - 8));
        var offset = 12;
        while (offset + 8 <= wav.Length)
        {
            var size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(wav.Slice(offset + 4, 4));
            if (wav.Slice(offset, 4).SequenceEqual("data"u8))
            {
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(wav.Slice(offset + 4, 4), (uint)(wav.Length - offset - 8));
                return;
            }
            var next = (long)offset + 8 + size + (size & 1);
            if (next > wav.Length)
                return; // un chunk che non sappiamo misurare prima di «data»: meglio non toccare nulla
            offset = (int)next;
        }
    }
}
