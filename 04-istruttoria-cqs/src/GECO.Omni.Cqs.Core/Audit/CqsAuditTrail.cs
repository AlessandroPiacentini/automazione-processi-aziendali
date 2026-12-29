using GECO.Omni.Audit;

namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Audit trail pratica-centrico del demo CQS (FASE 5.3): registra chiamate tool, estrazioni
/// documentali, verdetti judge e approvazioni umane su <see cref="IAuditLog"/> (hash-chain,
/// tamper-evident), ed espone la query «ricostruisci pratica X». Complementare a
/// <c>IJudgeAuditLog</c> (Judge.Storage.Sqlite): quest'ultimo resta l'archivio dei verdetti Judge in
/// sé, cablato automaticamente da <c>AddSqliteJudgeStore()</c>; questa classe dà una vista unificata
/// per pratica, comprese le azioni che il subsistema Judge non conosce (tool call, estrazioni, HIL).
/// </summary>
public sealed class CqsAuditTrail(IAuditLog auditLog) : ICqsAuditTrail
{
    private static string TargetPratica(string praticaId) => $"pratica:{praticaId}";

    // Implementazione esplicita di ICqsAuditTrail (Cqs.Abstractions, FASE 10): i metodi pubblici
    // sotto restituiscono Task<AuditEvent> (usato dai test e da chi vuole il record completo), ma
    // Abstractions non può referenziare AuditEvent (GECO.Omni.Audit) — l'interfaccia espone solo
    // Task, per restare ports-only, e delega alle stesse implementazioni.
    Task ICqsAuditTrail.RegistraChiamataToolAsync(string praticaId, string nomeTool, string actor, string esito, CancellationToken ct) =>
        RegistraChiamataToolAsync(praticaId, nomeTool, actor, esito, ct);

    Task ICqsAuditTrail.RegistraEstrazioneAsync(string praticaId, DocumentoPratica documento, CampoEstratto campo, string actor, CancellationToken ct) =>
        RegistraEstrazioneAsync(praticaId, documento, campo, actor, ct);

    Task ICqsAuditTrail.RegistraVerdettoJudgeAsync(string praticaId, string rubricId, string outcome, string actor, CancellationToken ct) =>
        RegistraVerdettoJudgeAsync(praticaId, rubricId, outcome, actor, ct);

    /// <summary>Registra l'esecuzione di un tool CQS.</summary>
    public Task<AuditEvent> RegistraChiamataToolAsync(
        string praticaId, string nomeTool, string actor, string esito, CancellationToken ct = default) =>
        auditLog.AppendAsync(new AuditEventDraft(
            Actor: actor,
            Action: $"tool:{nomeTool}",
            Target: TargetPratica(praticaId),
            Outcome: esito), ct);

    /// <summary>Registra l'estrazione di un singolo campo, con la sua provenienza documentale.</summary>
    public Task<AuditEvent> RegistraEstrazioneAsync(
        string praticaId, DocumentoPratica documento, CampoEstratto campo, string actor, CancellationToken ct = default) =>
        auditLog.AppendAsync(new AuditEventDraft(
            Actor: actor,
            Action: "estrazione_campo",
            Target: $"{TargetPratica(praticaId)}:documento:{documento.Id}:campo:{campo.Nome}",
            Outcome: campo.Valore is null ? "NonTrovato" : "Estratto"), ct);

    /// <summary>Registra l'esito di un giudizio Judge (es. gate di coerenza documentale).</summary>
    public Task<AuditEvent> RegistraVerdettoJudgeAsync(
        string praticaId, string rubricId, string outcome, string actor, CancellationToken ct = default) =>
        auditLog.AppendAsync(new AuditEventDraft(
            Actor: actor,
            Action: $"verdetto_judge:{rubricId}",
            Target: TargetPratica(praticaId),
            Outcome: outcome), ct);

    /// <summary>Registra una risposta umana a un punto HIL (chi ha approvato/rifiutato, e cosa).</summary>
    public Task<AuditEvent> RegistraApprovazioneUmanaAsync(
        string praticaId, PuntoHil punto, string approvatoDa, bool approvato, CancellationToken ct = default) =>
        auditLog.AppendAsync(new AuditEventDraft(
            Actor: approvatoDa,
            Action: $"approvazione_umana:{punto}",
            Target: TargetPratica(praticaId),
            Outcome: approvato ? "Approvato" : "Rifiutato"), ct);

    /// <summary>Ricostruisce la cronologia completa di una pratica, in ordine cronologico. «Rispondi a un'ispezione in un minuto» (§11.2 documento sorgente).</summary>
    public async Task<IReadOnlyList<AuditEvent>> RicostruisciPraticaAsync(string praticaId, CancellationToken ct = default)
    {
        var tutti = await auditLog.GetAllAsync(ct);
        var prefisso = TargetPratica(praticaId);

        return tutti
            .Where(e => e.Target == prefisso || e.Target.StartsWith($"{prefisso}:", StringComparison.Ordinal))
            .OrderBy(e => e.Timestamp)
            .ToList();
    }
}
