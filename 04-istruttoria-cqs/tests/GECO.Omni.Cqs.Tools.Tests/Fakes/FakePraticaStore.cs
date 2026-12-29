using System.Collections.Concurrent;
using System.Threading;
using GECO.Omni.Cqs;

namespace GECO.Omni.Cqs.Tools.Tests.Fakes;

/// <summary>
/// Fake di <see cref="IPraticaStore"/>: dizionario in-memory, scoped per (tenantId, id).
/// <see cref="ConcurrentDictionary{TKey,TValue}"/> (non un semplice <c>Dictionary</c>) e
/// <see cref="UpdateAsync"/> con lock per pratica — riproduce lo stesso comportamento sotto
/// concorrenza di <c>InMemoryPraticaStore</c> (Cqs.Core, non referenziabile da questo progetto
/// ports-only), necessario per i test di concorrenza su <c>EstraiDocumentoTool</c>.
/// </summary>
internal sealed class FakePraticaStore : IPraticaStore
{
    private readonly ConcurrentDictionary<(string, string), Pratica> _pratiche = new();
    private readonly ConcurrentDictionary<(string, string), byte[]> _documenti = new();
    private readonly ConcurrentDictionary<(string, string), Lock> _lockPerPratica = new();

    public Pratica? UltimaPraticaSalvata { get; private set; }

    public void Seed(Pratica pratica) => _pratiche[(pratica.TenantId, pratica.Id)] = pratica;

    public void SeedDocumento(string tenantId, string documentoId, byte[] contenuto) =>
        _documenti[(tenantId, documentoId)] = contenuto;

    public Task<Pratica?> GetAsync(string tenantId, string praticaId, CancellationToken ct = default) =>
        Task.FromResult(_pratiche.TryGetValue((tenantId, praticaId), out var p) ? p : null);

    public Task SaveAsync(Pratica pratica, CancellationToken ct = default)
    {
        _pratiche[(pratica.TenantId, pratica.Id)] = pratica;
        UltimaPraticaSalvata = pratica;
        return Task.CompletedTask;
    }

    public Task<Pratica?> UpdateAsync(string tenantId, string praticaId, Func<Pratica, Pratica> aggiorna, CancellationToken ct = default)
    {
        var chiave = (tenantId, praticaId);
        var gate = _lockPerPratica.GetOrAdd(chiave, static _ => new Lock());

        lock (gate)
        {
            if (!_pratiche.TryGetValue(chiave, out var praticaCorrente))
                return Task.FromResult<Pratica?>(null);

            var praticaAggiornata = aggiorna(praticaCorrente);
            _pratiche[chiave] = praticaAggiornata;
            UltimaPraticaSalvata = praticaAggiornata;
            return Task.FromResult<Pratica?>(praticaAggiornata);
        }
    }

    public Task<Stream?> GetDocumentContentAsync(string tenantId, string documentoId, CancellationToken ct = default)
    {
        Stream? stream = _documenti.TryGetValue((tenantId, documentoId), out var bytes) ? new MemoryStream(bytes) : null;
        return Task.FromResult(stream);
    }

    public Task SaveDocumentContentAsync(string tenantId, string documentoId, Stream contenuto, CancellationToken ct = default) =>
        throw new NotSupportedException();
}
