using GECO.Omni.Abstractions;

namespace GECO.Omni.Cqs.Certification.Tests.Fakes;

/// <summary>
/// Cattura ogni <see cref="AiUsage"/> registrato da <c>OpenAiResponsesClient.OneShotAsync&lt;T&gt;</c>.
/// <b>Thread-safe</b> (lock su ogni accesso): inizialmente pensata per un harness senza concorrenza
/// (un documento alla volta), ma <c>CoerenzaDocumentaleGate</c> ora esegue l'ensemble di giudizi con
/// <c>Task.WhenAll</c> — più chiamate concorrenti
/// scrivono qui in parallelo, e una <see cref="List{T}"/> non sincronizzata avrebbe perso
/// registrazioni sotto quel carico (misurato: costi apparentemente a zero su ripetizioni che invece
/// avevano consumato token reali).
/// </summary>
internal sealed class InMemoryUsageSink : IAiUsageSink
{
    private readonly List<(string Model, AiUsage Usage)> _registrazioni = [];
    private readonly Lock _lock = new();

    public IReadOnlyList<(string Model, AiUsage Usage)> Registrazioni
    {
        get { lock (_lock) return _registrazioni.ToList(); }
    }

    public Task RecordAsync(string model, AiUsage usage)
    {
        lock (_lock)
            _registrazioni.Add((model, usage));
        return Task.CompletedTask;
    }

    /// <summary>Le registrazioni aggiunte da quando è stato letto <paramref name="daIndice"/> in poi.</summary>
    public IReadOnlyList<AiUsage> Da(int daIndice)
    {
        lock (_lock)
            return _registrazioni.Skip(daIndice).Select(r => r.Usage).ToList();
    }

    public int Conteggio { get { lock (_lock) return _registrazioni.Count; } }
}
