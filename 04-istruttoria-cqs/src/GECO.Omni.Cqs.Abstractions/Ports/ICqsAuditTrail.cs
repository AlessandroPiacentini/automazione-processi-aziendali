namespace GECO.Omni.Cqs;

/// <summary>
/// Port dell'audit trail pratica-centrico del demo CQS: registra le esecuzioni dei tool così che
/// ogni pratica possa essere ricostruita («rispondi a un'ispezione in un minuto», §11.2 documento
/// sorgente). Promosso ad Abstractions in FASE 10 — implementato da <c>CqsAuditTrail</c> in
/// <c>Cqs.Core</c>, iniettato nei tool (ports-only, mai una dipendenza da <c>Cqs.Core</c>) esattamente
/// come <see cref="ICoerenzaDocumentaleGate"/> in FASE 6. Non espone la registrazione delle
/// approvazioni umane (HIL) né la query di ricostruzione: nessun tool ne ha bisogno oggi — restano
/// sull'implementazione concreta.
/// </summary>
public interface ICqsAuditTrail
{
    /// <summary>Registra l'esecuzione di un tool CQS.</summary>
    Task RegistraChiamataToolAsync(string praticaId, string nomeTool, string actor, string esito, CancellationToken ct = default);

    /// <summary>Registra l'estrazione di un singolo campo, con la sua provenienza documentale.</summary>
    Task RegistraEstrazioneAsync(string praticaId, DocumentoPratica documento, CampoEstratto campo, string actor, CancellationToken ct = default);

    /// <summary>Registra l'esito di un giudizio Judge (es. gate di coerenza documentale).</summary>
    Task RegistraVerdettoJudgeAsync(string praticaId, string rubricId, string outcome, string actor, CancellationToken ct = default);
}
