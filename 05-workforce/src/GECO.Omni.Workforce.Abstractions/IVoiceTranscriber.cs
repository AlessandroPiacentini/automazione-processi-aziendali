namespace GECO.Omni.Workforce;

/// <summary>Trascrive un vocale del CEO in testo (FR-002): il testo poi segue la stessa strada di un messaggio scritto.</summary>
public interface IVoiceTranscriber
{
    /// <summary>Trascrive l'audio. Null se non riesce o non c'è parlato: chi chiama lo dice al CEO, non inventa un testo.</summary>
    ValueTask<string?> TranscribeAsync(Stream audio, string mimeType, CancellationToken ct = default);
}
