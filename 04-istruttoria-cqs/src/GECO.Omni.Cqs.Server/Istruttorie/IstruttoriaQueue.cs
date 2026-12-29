using System.Threading.Channels;

namespace GECO.Omni.Cqs.Server.Istruttorie;

/// <summary>
/// Un'istruttoria in coda — tutto ciò che serve al worker per caricare pratica/definizione/documenti è
/// già nel database (chiave, non un payload duplicato). <paramref name="Ricalcolo"/> (F3.3, ADR-05):
/// <c>true</c> per un'esecuzione innescata da una correzione — il worker userà
/// <see cref="Correzioni.RicalcoloDocumentExtractor"/> al posto di <see cref="IEstrattoreFactory"/>,
/// zero chiamate al modello per costruzione (nessun canale verso il client LLM in quella classe).
/// </summary>
public sealed record IstruttoriaJob(string TenantId, string PraticaId, string EsecuzioneId, bool Ricalcolo = false);

/// <summary>
/// Coda delle istruttorie da eseguire (ADR-10: "esecuzioni in coda con un worker, <c>BackgroundService</c>
/// + <c>Channel</c>, concorrenza configurabile"). Un solo processo in questo WP (POC): il lock sul
/// database per più istanze (architettura §7) non è implementato qui — dichiarato, non necessario finché
/// il prodotto gira come un'unica istanza.
/// </summary>
public sealed class IstruttoriaQueue
{
    private readonly Channel<IstruttoriaJob> _canale = Channel.CreateUnbounded<IstruttoriaJob>(
        new UnboundedChannelOptions { SingleReader = false, SingleWriter = false });

    public async Task AccodaAsync(IstruttoriaJob job, CancellationToken ct = default) =>
        await _canale.Writer.WriteAsync(job, ct);

    public IAsyncEnumerable<IstruttoriaJob> LeggiTuttiAsync(CancellationToken ct = default) =>
        _canale.Reader.ReadAllAsync(ct);
}
