using System.Collections.Concurrent;
using System.Threading;

namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Implementazione in-memory di <see cref="IPraticaStore"/>. Adatta per sviluppo/demo/test — stato
/// perso al riavvio del processo, non condiviso tra istanze. Per un demo multi-sessione persistente
/// andrebbe sostituita con un backend reale (SQLite, coerente con lo stack già usato da Judge/Audit).
/// </summary>
public sealed class InMemoryPraticaStore : IPraticaStore
{
    private readonly ConcurrentDictionary<(string TenantId, string PraticaId), Pratica> _pratiche = new();
    private readonly ConcurrentDictionary<(string TenantId, string DocumentoId), byte[]> _documenti = new();

    /// <summary>
    /// Un <see cref="Lock"/> per <c>(tenantId, praticaId)</c>, creato pigramente — serializza le
    /// <see cref="UpdateAsync"/> concorrenti sulla STESSA pratica (pratiche diverse restano
    /// completamente parallele, nessuna contesa tra tenant/pratiche diverse).
    /// </summary>
    private readonly ConcurrentDictionary<(string TenantId, string PraticaId), Lock> _lockPerPratica = new();

    /// <inheritdoc/>
    public Task<Pratica?> GetAsync(string tenantId, string praticaId, CancellationToken ct = default)
    {
        _pratiche.TryGetValue((tenantId, praticaId), out var pratica);
        return Task.FromResult(pratica);
    }

    /// <inheritdoc/>
    public Task SaveAsync(Pratica pratica, CancellationToken ct = default)
    {
        _pratiche[(pratica.TenantId, pratica.Id)] = pratica;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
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
            return Task.FromResult<Pratica?>(praticaAggiornata);
        }
    }

    /// <inheritdoc/>
    public Task<Stream?> GetDocumentContentAsync(string tenantId, string documentoId, CancellationToken ct = default)
    {
        Stream? stream = _documenti.TryGetValue((tenantId, documentoId), out var bytes)
            ? new MemoryStream(bytes, writable: false)
            : null;
        return Task.FromResult(stream);
    }

    /// <inheritdoc/>
    public async Task SaveDocumentContentAsync(string tenantId, string documentoId, Stream contenuto, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await contenuto.CopyToAsync(buffer, ct);
        _documenti[(tenantId, documentoId)] = buffer.ToArray();
    }
}
