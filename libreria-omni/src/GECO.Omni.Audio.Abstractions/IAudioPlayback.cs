using GECO.Omni.Audio.Abstractions.Models;

namespace GECO.Omni.Audio.Abstractions;

/// <summary>Riproduce audio (es. risposte vocali sintetizzate) sul dispositivo di output locale.</summary>
public interface IAudioPlayback
{
    /// <summary>Riproduce <paramref name="audioStream"/> nel <paramref name="format"/> indicato. Attende il completamento.</summary>
    Task PlayAsync(Stream audioStream, AudioFormat format, CancellationToken ct);

    /// <summary>Interrompe la riproduzione in corso. Nessun effetto se non è in corso.</summary>
    Task StopAsync(CancellationToken ct);

    /// <summary><c>true</c> mentre una <see cref="PlayAsync"/> è in corso.</summary>
    bool IsPlaying { get; }
}
