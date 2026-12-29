using GECO.Omni.Audit;

namespace GECO.Omni.Cqs.Server.Registro;

/// <summary>
/// ADR-06: vista pratica-centrica sopra <see cref="IAuditLog"/> (hash-chain SHA-256, tamper-evident,
/// <c>GECO.Omni.Audit</c>) — una voce per inizio/fine esecuzione, per ogni passo, per ogni correzione,
/// per ogni decisione, per ogni cancellazione. Scritta qui, nell'host (non in <c>Cqs.Core</c>): il
/// vocabolario di azioni (esecuzione/correzione/decisione, concetti del PRODOTTO — ciclo di vita della
/// pratica) è diverso da quello di <c>CqsAuditTrail</c> (tool/estrazione/verdetto-judge/HIL, il vecchio
/// percorso ad agente di <c>legacy/</c>) — non lo stesso trail, una nuova classe scritta apposta,
/// coerente con ADR-12 ("host, API... → prodotto").
///
/// <para><b>Nessun valore di campo, nessun dato personale, in nessuna voce</b> (ADR-06): solo
/// identificativi (pratica/esecuzione/correzione/decisione/documento/campo PER NOME) ed esiti di
/// vocabolario chiuso (stato del passo, classe dell'esito, esito della decisione) — mai un
/// <c>CampoEstratto.Valore</c>, mai un <c>Motivazione</c>/<c>Dettaglio</c> testuale che potrebbe
/// incorporare un valore letto da un documento.</para>
/// </summary>
public sealed class RegistroPraticaTrail(IAuditLog auditLog)
{
    private static string TargetPratica(string praticaId) => $"pratica:{praticaId}";
    private static string TargetEsecuzione(string praticaId, string esecuzioneId) => $"{TargetPratica(praticaId)}:esecuzione:{esecuzioneId}";

    public Task<AuditEvent> RegistraEsecuzioneAvviataAsync(string praticaId, string esecuzioneId, string tipo, string actor, CancellationToken ct = default) =>
        auditLog.AppendAsync(new AuditEventDraft(
            Actor: actor,
            Action: "esecuzione:avviata",
            Target: TargetEsecuzione(praticaId, esecuzioneId),
            Outcome: tipo), ct); // tipo: "completa"/"ricalcolo" — vocabolario chiuso, non un dato di pratica

    /// <summary>Impronta di configurazione (ADR-07) — SOLO gli hash/identificativi, mai il contenuto della definizione/policy stessa.</summary>
    public Task<AuditEvent> RegistraImprontaConfigurazioneAsync(string praticaId, string esecuzioneId, string improntaJson, string actor, CancellationToken ct = default) =>
        auditLog.AppendAsync(new AuditEventDraft(
            Actor: actor,
            Action: "esecuzione:impronta_configurazione",
            Target: TargetEsecuzione(praticaId, esecuzioneId),
            InputHash: ImprontaConfigurazione.Sha256Di(improntaJson),
            Outcome: "Registrata"), ct);

    public Task<AuditEvent> RegistraPassoAsync(string praticaId, string esecuzioneId, string capacita, string stato, CancellationToken ct = default) =>
        auditLog.AppendAsync(new AuditEventDraft(
            Actor: "sistema",
            Action: $"esecuzione:passo:{capacita}",
            Target: TargetEsecuzione(praticaId, esecuzioneId),
            Outcome: stato), ct); // stato: "pass"/"block" — mai il Dettaglio testuale del passo

    public Task<AuditEvent> RegistraEsecuzioneConclusaAsync(string praticaId, string esecuzioneId, string classeEsitoOStato, CancellationToken ct = default) =>
        auditLog.AppendAsync(new AuditEventDraft(
            Actor: "sistema",
            Action: "esecuzione:conclusa",
            Target: TargetEsecuzione(praticaId, esecuzioneId),
            Outcome: classeEsitoOStato), ct); // ClasseEsito (Verde/Ambra/Rosso) o "errore" — id di vocabolario chiuso, mai un valore

    public Task<AuditEvent> RegistraCorrezioneAsync(string praticaId, long correzioneId, string? documentoId, string nomeCampo, string actor, CancellationToken ct = default) =>
        auditLog.AppendAsync(new AuditEventDraft(
            Actor: actor,
            Action: "correzione",
            Target: $"{TargetPratica(praticaId)}:correzione:{correzioneId}:documento:{documentoId}:campo:{nomeCampo}",
            Outcome: "Registrata"), ct); // mai ValoreOriginale/ValoreCorretto/Motivazione

    public Task<AuditEvent> RegistraDecisioneAsync(string praticaId, string decisioneId, string esito, string actor, CancellationToken ct = default) =>
        auditLog.AppendAsync(new AuditEventDraft(
            Actor: actor,
            Action: "decisione",
            Target: $"{TargetPratica(praticaId)}:decisione:{decisioneId}",
            Outcome: esito), ct); // esito: approvata/respinta/integrazione_richiesta — vocabolario chiuso della decisione, mai la Motivazione testuale

    /// <summary>
    /// F3.11, ADR "tempo operatore" (06-misurazione-poc.md §3.6): registrato alla PRIMA apertura
    /// dell'esito nella UI per una data esecuzione — misura "dall'evento esito.aperto alla decisione".
    /// La UI chiama questo endpoint una sola volta per esecuzione (client-side, non deduplicato qui: un
    /// secondo "aperto" sulla stessa esecuzione è comunque un fatto vero, un secondo sguardo, non un
    /// errore — la misura a valle sceglierà se usare il primo o l'ultimo).
    /// </summary>
    public Task<AuditEvent> RegistraEsitoApertoAsync(string praticaId, string esecuzioneId, string actor, CancellationToken ct = default) =>
        auditLog.AppendAsync(new AuditEventDraft(
            Actor: actor,
            Action: "esito:aperto",
            Target: TargetEsecuzione(praticaId, esecuzioneId),
            Outcome: "Aperto"), ct);

    public Task<AuditEvent> RegistraCancellazioneAsync(string praticaId, string actor, CancellationToken ct = default) =>
        auditLog.AppendAsync(new AuditEventDraft(
            Actor: actor,
            Action: "cancellazione",
            Target: TargetPratica(praticaId),
            Outcome: "Cancellata"), ct);

    /// <summary>La cronologia completa di una pratica, in ordine cronologico — «rispondi a un'ispezione in un minuto».</summary>
    public async Task<IReadOnlyList<AuditEvent>> RegistroAsync(string praticaId, CancellationToken ct = default)
    {
        var tutti = await auditLog.GetAllAsync(ct);
        var prefisso = TargetPratica(praticaId);
        return tutti
            .Where(e => e.Target == prefisso || e.Target.StartsWith($"{prefisso}:", StringComparison.Ordinal))
            .OrderBy(e => e.Timestamp)
            .ToList();
    }

    /// <summary>Verifica l'integrità dell'INTERA catena hash del registro (non solo le voci di questa pratica — la catena è unica, ADR-06).</summary>
    public Task<bool> VerificaIntegritaAsync(CancellationToken ct = default) => auditLog.VerifyIntegrityAsync(ct);
}
