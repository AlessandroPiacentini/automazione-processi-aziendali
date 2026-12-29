namespace GECO.Omni.Audio.Whisper;

/// <summary>Configurazione di <see cref="WhisperAudioTranscriber"/>.</summary>
public sealed class WhisperOptions
{
    /// <summary>Dimensione del modello Whisper: <c>tiny</c>, <c>base</c>, <c>small</c>, <c>medium</c>, <c>large</c>.</summary>
    public string ModelSize { get; set; } = "base";

    /// <summary>Path locale di un modello già scaricato. <c>null</c> = auto-download in <see cref="ModelCacheDirectory"/>.</summary>
    public string? ModelPath { get; set; }

    /// <summary>Directory di cache per l'auto-download del modello. Ignorata se <see cref="ModelPath"/> è impostato.</summary>
    public string ModelCacheDirectory { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GECO", "Omni", "models", "whisper");

    /// <summary>Lingua attesa (es. <c>"it"</c>). <c>"auto"</c> = rilevamento automatico.</summary>
    public string Language { get; set; } = "auto";

    /// <summary>Se <c>true</c>, traduce sempre l'audio in inglese.</summary>
    public bool Translate { get; set; }
}
