using System.Threading.Channels;

namespace GECO.Omni.Core;

/// <summary>
/// Servizio scoped che consente il controllo esterno di un orchestratore agentico in esecuzione.
/// Supporta pausa/ripresa e iniezione di messaggi in volo.
/// </summary>
public sealed class AgentExecutionControl
{
    private readonly SemaphoreSlim _pauseGate = new(1, 1);
    private readonly Channel<string> _injectedMessages = Channel.CreateUnbounded<string>();
    private volatile bool _isPaused;

    public bool IsPaused => _isPaused;

    /// <summary>Mette in pausa l'orchestratore al prossimo confine di turno.</summary>
    public void Pause()
    {
        if (_isPaused) return;
        _isPaused = true;
        _pauseGate.Wait();
    }

    /// <summary>Riprende un orchestratore in pausa.</summary>
    public void Resume()
    {
        if (!_isPaused) return;
        _isPaused = false;
        _pauseGate.Release();
    }

    /// <summary>Chiamato dall'orchestratore tra i turni. Blocca se in pausa.</summary>
    public async Task WaitIfPausedAsync(CancellationToken ct)
    {
        if (!_isPaused) return;
        await _pauseGate.WaitAsync(ct);
        _pauseGate.Release();
    }

    /// <summary>Inietta un messaggio utente da includere nel turno successivo.</summary>
    public void InjectMessage(string message) =>
        _injectedMessages.Writer.TryWrite(message);

    /// <summary>Raccoglie tutti i messaggi iniettati in sospeso e svuota la coda.</summary>
    public IReadOnlyList<string> DrainInjectedMessages()
    {
        var messages = new List<string>();
        while (_injectedMessages.Reader.TryRead(out var msg))
            messages.Add(msg);
        return messages;
    }
}
