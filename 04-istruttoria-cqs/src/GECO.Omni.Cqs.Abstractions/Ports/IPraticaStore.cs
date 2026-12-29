namespace GECO.Omni.Cqs;

/// <summary>
/// Persistenza della pratica in istruttoria e del contenuto grezzo dei documenti caricati. Non
/// previsto esplicitamente dal piano in FASE 2.1.7 (che elenca solo i port di calcolo/verifica), ma
/// necessario perché i tool d'agente (FASE 6) possano operare su una pratica reale tra una chiamata
/// tool e l'altra — sempre con lettura/scrittura scoped al <c>TenantId</c> del contesto server-side.
/// </summary>
public interface IPraticaStore
{
    /// <summary>Recupera la pratica, o null se non esiste (o non appartiene al tenant).</summary>
    Task<Pratica?> GetAsync(string tenantId, string praticaId, CancellationToken ct = default);

    /// <summary>Salva (crea o sovrascrive) la pratica. Per la prima scrittura (seeding iniziale, un solo scrittore) — per un aggiornamento in lettura-modifica-scrittura su una pratica già esistente usare <see cref="UpdateAsync"/>.</summary>
    Task SaveAsync(Pratica pratica, CancellationToken ct = default);

    /// <summary>
    /// Legge la pratica corrente, applica <paramref name="aggiorna"/> e salva il risultato — in modo
    /// atomico rispetto ad altre <see cref="UpdateAsync"/>/<see cref="SaveAsync"/> concorrenti sulla
    /// stessa <c>(tenantId, praticaId)</c>. Usare per ogni lettura-modifica-scrittura su una pratica
    /// che può essere toccata da più tool call concorrenti nello stesso turno d'agente (es. più
    /// <c>estrai_documento</c> in parallelo sulla stessa pratica): un <see cref="GetAsync"/> seguito
    /// da un <see cref="SaveAsync"/> separato non è atomico — sotto scrittura concorrente perde
    /// aggiornamenti (last-write-wins) e fa ragionare <paramref name="aggiorna"/> su uno stato letto
    /// prima che le chiamate sorelle avessero salvato la propria modifica, vanificando qualunque
    /// controllo che dipenda dallo stato completo della pratica (es. riconciliazione cross-documento).
    /// </summary>
    /// <returns>La pratica aggiornata (quella salvata), o null se la pratica non esiste.</returns>
    Task<Pratica?> UpdateAsync(string tenantId, string praticaId, Func<Pratica, Pratica> aggiorna, CancellationToken ct = default);

    /// <summary>Recupera il contenuto grezzo di un documento caricato, o null se non presente.</summary>
    Task<Stream?> GetDocumentContentAsync(string tenantId, string documentoId, CancellationToken ct = default);

    /// <summary>Salva il contenuto grezzo di un documento caricato.</summary>
    Task SaveDocumentContentAsync(string tenantId, string documentoId, Stream contenuto, CancellationToken ct = default);
}
