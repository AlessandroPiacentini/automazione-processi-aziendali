namespace GECO.Omni.Audio.Abstractions.Models;

/// <summary>Formato del flusso audio scambiato tra cattura, playback e trascrizione.</summary>
public enum AudioFormat
{
    /// <summary>PCM 16 bit raw, senza contenitore (nessun header).</summary>
    Pcm16,

    /// <summary>MPEG Layer 3.</summary>
    Mp3,

    /// <summary>Ogg Vorbis.</summary>
    Ogg,

    /// <summary>RIFF/WAVE (header incluso).</summary>
    Wav,
}
