namespace GECO.Omni.Istruttoria;

/// <summary>Persistenza della <see cref="PraticaGenerica"/> e del contenuto grezzo dei documenti caricati — equivalente generico di <c>IPraticaStore</c> (Cqs.Abstractions), stessa disciplina di scoping per <c>TenantId</c>.</summary>
public interface IPraticaGenericaStore
{
    /// <summary>Recupera la pratica, o null se non esiste (o non appartiene al tenant).</summary>
    Task<PraticaGenerica?> GetAsync(string tenantId, string praticaId, CancellationToken ct = default);

    /// <summary>Salva (crea o sovrascrive) la pratica. Per la prima scrittura — per un aggiornamento in lettura-modifica-scrittura usare <see cref="UpdateAsync"/>.</summary>
    Task SaveAsync(PraticaGenerica pratica, CancellationToken ct = default);

    /// <summary>Legge, applica <paramref name="aggiorna"/> e salva atomicamente rispetto ad altre chiamate concorrenti sulla stessa <c>(tenantId, praticaId)</c> — stesso motivo di <c>IPraticaStore.UpdateAsync</c> (Cqs.Abstractions): più <c>estrai_documento</c> concorrenti sulla stessa pratica non devono perdersi aggiornamenti a vicenda.</summary>
    Task<PraticaGenerica?> UpdateAsync(string tenantId, string praticaId, Func<PraticaGenerica, PraticaGenerica> aggiorna, CancellationToken ct = default);

    /// <summary>
    /// Recupera il contenuto grezzo di un documento caricato, o null se non presente.
    /// F2.9 (`07-roadmap-work-package.md`): la chiave include <paramref name="praticaId"/> — prima ne era
    /// priva (solo <c>(tenantId, documentoId)</c>), e <c>documentoId</c> era generato dal nome file
    /// (<c>AnteprimaCaricamento</c>, prodotto): due pratiche diverse dello stesso tenant con un documento
    /// dallo stesso nome file (es. due candidati che caricano entrambi "ObisM.pdf") avrebbero condiviso
    /// la stessa chiave, l'una sovrascrivendo silenziosamente il contenuto dell'altra. Non osservabile
    /// nella demo (un <see cref="IPraticaGenericaStore"/> nuovo per ogni esecuzione), ma un difetto reale
    /// per qualunque host con uno store persistente e pratiche concorrenti (F3.1/F3.2) — corretto qui,
    /// prima che quell'host esista. <b>Cambio incompatibile</b>: ogni implementazione esistente di questa
    /// interfaccia deve aggiungere il parametro.
    /// </summary>
    Task<Stream?> GetDocumentContentAsync(string tenantId, string praticaId, string documentoId, CancellationToken ct = default);

    /// <summary>Salva il contenuto grezzo di un documento caricato — stessa chiave a tre di <see cref="GetDocumentContentAsync"/> (F2.9).</summary>
    Task SaveDocumentContentAsync(string tenantId, string praticaId, string documentoId, Stream contenuto, CancellationToken ct = default);
}
