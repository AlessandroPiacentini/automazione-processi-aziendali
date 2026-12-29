using System.Collections.Concurrent;
using GECO.Omni.Istruttoria;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Demo;

/// <summary>
/// Implementazione in-memory di <see cref="IPraticaGenericaStore"/> — equivalente generico di
/// <c>InMemoryPraticaStore</c> (Cqs.Core). Stato perso al riavvio del processo, adatta per
/// sviluppo/demo (stesso principio, "non è codice di produzione indurito").
/// </summary>
public sealed class InMemoryPraticaGenericaStore : IPraticaGenericaStore
{
    private readonly ConcurrentDictionary<(string TenantId, string PraticaId), PraticaGenerica> _pratiche = new();
    // F2.9: chiave a tre (prima solo TenantId+DocumentoId — un documentoId generato dal nome file, come
    // faceva AnteprimaCaricamento prima di questo WP, avrebbe fatto collidere due pratiche diverse dello
    // stesso tenant con un documento dallo stesso nome, es. due candidati che caricano "ObisM.pdf").
    private readonly ConcurrentDictionary<(string TenantId, string PraticaId, string DocumentoId), byte[]> _documenti = new();
    private readonly ConcurrentDictionary<(string TenantId, string PraticaId), Lock> _lockPerPratica = new();

    /// <inheritdoc/>
    public Task<PraticaGenerica?> GetAsync(string tenantId, string praticaId, CancellationToken ct = default)
    {
        _pratiche.TryGetValue((tenantId, praticaId), out var pratica);
        return Task.FromResult(pratica);
    }

    /// <inheritdoc/>
    public Task SaveAsync(PraticaGenerica pratica, CancellationToken ct = default)
    {
        _pratiche[(pratica.TenantId, pratica.Id)] = pratica;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<PraticaGenerica?> UpdateAsync(string tenantId, string praticaId, Func<PraticaGenerica, PraticaGenerica> aggiorna, CancellationToken ct = default)
    {
        var chiave = (tenantId, praticaId);
        var gate = _lockPerPratica.GetOrAdd(chiave, static _ => new Lock());

        lock (gate)
        {
            if (!_pratiche.TryGetValue(chiave, out var praticaCorrente))
                return Task.FromResult<PraticaGenerica?>(null);

            var praticaAggiornata = aggiorna(praticaCorrente);
            _pratiche[chiave] = praticaAggiornata;
            return Task.FromResult<PraticaGenerica?>(praticaAggiornata);
        }
    }

    /// <inheritdoc/>
    public Task<Stream?> GetDocumentContentAsync(string tenantId, string praticaId, string documentoId, CancellationToken ct = default)
    {
        Stream? stream = _documenti.TryGetValue((tenantId, praticaId, documentoId), out var bytes)
            ? new MemoryStream(bytes, writable: false)
            : null;
        return Task.FromResult(stream);
    }

    /// <inheritdoc/>
    public async Task SaveDocumentContentAsync(string tenantId, string praticaId, string documentoId, Stream contenuto, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await contenuto.CopyToAsync(buffer, ct);
        _documenti[(tenantId, praticaId, documentoId)] = buffer.ToArray();
    }
}
