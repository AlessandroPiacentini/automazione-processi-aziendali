namespace GECO.Omni.Audio.Abstractions.Models;

/// <summary>Opzioni per una singola richiesta di trascrizione (<see cref="IAudioTranscriber"/>).</summary>
public sealed class TranscriptionOptions
{
    /// <summary>Lingua attesa (es. <c>"it"</c>, <c>"en"</c>). <c>null</c> = rilevamento automatico.</summary>
    public string? Language { get; init; }

    /// <summary>Suggerimento di contesto per il modello (es. vocabolario di dominio atteso).</summary>
    public string? Prompt { get; init; }

    /// <summary>Temperatura di campionamento del modello, se supportata dall'implementazione.</summary>
    public double? Temperature { get; init; }
}
