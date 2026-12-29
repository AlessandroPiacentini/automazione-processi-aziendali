using GECO.Omni.Audio.Abstractions.Models;

namespace GECO.Omni.Audio.Abstractions;

/// <summary>Cattura audio dal microfono o da un'altra sorgente audio locale.</summary>
public interface IAudioCapture
{
    /// <summary>
    /// Avvia la cattura. <paramref name="onChunk"/> viene invocato per ogni blocco PCM16 raw non appena
    /// disponibile — nessun buffering implicito oltre quello richiesto dal dispositivo.
    /// </summary>
    Task StartAsync(AudioCaptureOptions options, Func<byte[], Task> onChunk, CancellationToken ct);

    /// <summary>Ferma la cattura avviata da <see cref="StartAsync"/>. Nessun effetto se non è in corso.</summary>
    Task StopAsync(CancellationToken ct);

    /// <summary><c>true</c> tra una <see cref="StartAsync"/> e la corrispondente <see cref="StopAsync"/>.</summary>
    bool IsCapturing { get; }
}
