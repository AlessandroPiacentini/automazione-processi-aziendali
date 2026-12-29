namespace GECO.Omni.Judge;

/// <summary>
/// Notifica inviata a un <see cref="IAlertSink"/> quando una <see cref="IJudgePolicy"/> decide
/// <see cref="PolicyAction.Alert"/> su un verdetto. In V1 il dispatch avviene dal watch worker
/// di <c>GECO.Omni.Judge.Monitoring</c> dopo <see cref="IJudgeService.AdjudicateCaseAsync"/>,
/// non per ogni <see cref="IJudgeService.JudgeAsync"/> one-shot.
/// </summary>
/// <param name="TenantId">Tenant proprietario del verdetto che ha generato l'alert.</param>
/// <param name="Subject">Soggetto giudicato.</param>
/// <param name="VerdictId">Identificativo del verdetto che ha scatenato l'alert.</param>
/// <param name="Outcome">Esito complessivo del verdetto.</param>
/// <param name="Reason">Motivazione concatenata delle policy che hanno deciso l'alert.</param>
/// <param name="Summary">Riepilogo leggibile del verdetto.</param>
/// <param name="IssuedAt">Istante di emissione del verdetto che ha originato l'alert.</param>
public sealed record AlertPayload(
    string TenantId,
    JudgmentSubject Subject,
    string VerdictId,
    VerdictOutcome Outcome,
    string Reason,
    string Summary,
    DateTimeOffset IssuedAt);
