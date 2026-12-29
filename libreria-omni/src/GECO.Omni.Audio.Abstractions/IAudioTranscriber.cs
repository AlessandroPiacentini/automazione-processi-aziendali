using GECO.Omni.Audio.Abstractions.Models;

namespace GECO.Omni.Audio.Abstractions;

/// <summary>Converte audio parlato in testo (Speech-to-Text).</summary>
public interface IAudioTranscriber
{
    /// <summary>Trascrive un flusso audio (WAV/MP3/OGG a seconda dell'implementazione).</summary>
    Task<TranscriptionResult> TranscribeAsync(Stream audioStream, TranscriptionOptions options, CancellationToken ct);

    /// <summary>Trascrive PCM16 raw (stesso formato prodotto da <see cref="IAudioCapture"/>).</summary>
    Task<TranscriptionResult> TranscribeAsync(byte[] pcmData, TranscriptionOptions options, CancellationToken ct);
}
