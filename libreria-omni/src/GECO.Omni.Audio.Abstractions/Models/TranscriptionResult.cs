namespace GECO.Omni.Audio.Abstractions.Models;

/// <summary>Esito di una trascrizione Speech-to-Text (<see cref="IAudioTranscriber"/>).</summary>
/// <param name="Text">Testo trascritto (vuoto se l'audio non conteneva parlato riconoscibile).</param>
/// <param name="Language">Lingua rilevata o richiesta.</param>
/// <param name="Confidence">Confidenza del modello, 0.0-1.0. <c>null</c> se l'implementazione non la espone.</param>
/// <param name="Duration">Durata dell'audio trascritto.</param>
public sealed record TranscriptionResult(string Text, string? Language, double? Confidence, TimeSpan Duration);
