namespace GECO.Omni.Audio.Abstractions.Models;

/// <summary>Opzioni per una sessione di cattura audio (<see cref="IAudioCapture"/>).</summary>
public sealed class AudioCaptureOptions
{
    /// <summary>Frequenza di campionamento in Hz. Default 16000 (ottimale per STT).</summary>
    public int SampleRate { get; init; } = 16000;

    /// <summary>Numero di canali. Default 1 (mono).</summary>
    public int Channels { get; init; } = 1;

    /// <summary>Formato dei chunk consegnati. Solo <see cref="AudioFormat.Pcm16"/> è supportato in cattura.</summary>
    public AudioFormat Format { get; init; } = AudioFormat.Pcm16;
}
