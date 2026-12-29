using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Guardrails;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Anomalies;

public sealed record AnomalyDetectionResult(IReadOnlyList<string> Actions);

/// <summary>
/// "il sistema si ferma da solo prima che l'errore diventi caro": sei controlli.
/// I primi quattro fermano gli invii, gli ultimi due (reply rate, costo per risposta) aprono solo un'escalation.
/// Diretto su <see cref="CrmDbContext"/> (stesso pattern di <see cref="Guardrails.GuardrailEvaluator"/>,
/// non uno-a-uno per ogni metrica su un repository dedicato): query cross-aggregate ad hoc, non
/// riusabili altrove.
/// </summary>
public class AnomalyDetector(
    CrmDbContext dbContext,
    ISendJobQueue sendJobQueue,
    IGuardrailService guardrailService,
    IVerticalRepository verticalRepository,
    IEscalationRepository escalationRepository,
    IUnitOfWork unitOfWork)
{
    public const int BounceMinSends = 10;
    public const double BounceRateThreshold = 0.10;
    public const int UnsubscribeDailyThreshold = 3;
    /// <summary>
    /// Nessun enum "ostile" esiste nel dominio (solo <see cref="ActivityOutcome.Negativa"/>) —
    /// interpretazione dichiarata: <c>Negativa</c> è il
    /// segnale strutturato più vicino disponibile oggi (una risposta ostile è comunque negativa,
    /// anche se non ogni negativa è ostile).
    /// </summary>
    public const int HostileReplyDailyThreshold = 2;
    public const int ConsecutiveSmtpFailureThreshold = 5;
    public const int ReplyRateMinSends30d = 30;
    public const double ReplyRateDropFraction = 0.5;
    /// <summary>Costo per risposta a 7gg oltre il +50% della media dei 30gg precedenti (finestra 8-37gg fa), con almeno 10 risposte nella finestra a 7gg.</summary>
    public const int CostPerReplyMinReplies7d = 10;
    public const double CostPerReplySpikeFraction = 1.5;

    public async Task<AnomalyDetectionResult> RunAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var alreadyDisabledScopes = (await guardrailService.GetAllStatesAsync(cancellationToken))
            .Where(s => !s.SendingEnabled)
            .Select(s => s.Scope)
            .ToHashSet();

        var actions = new List<string>();
        actions.AddRange(await CheckBounceRateAsync(utcNow, alreadyDisabledScopes, cancellationToken));
        actions.AddRange(await CheckUnsubscribesAsync(utcNow, alreadyDisabledScopes, cancellationToken));
        actions.AddRange(await CheckHostileRepliesAsync(utcNow, alreadyDisabledScopes, cancellationToken));

        var smtpAction = await CheckConsecutiveSmtpFailuresAsync(alreadyDisabledScopes, cancellationToken);
        if (smtpAction is not null)
        {
            actions.Add(smtpAction);
        }

        var replyRateAction = await CheckReplyRateDropAsync(utcNow, cancellationToken);
        if (replyRateAction is not null)
        {
            actions.Add(replyRateAction);
        }

        var costSpikeAction = await CheckCostPerReplySpikeAsync(utcNow, cancellationToken);
        if (costSpikeAction is not null)
        {
            actions.Add(costSpikeAction);
        }

        return new AnomalyDetectionResult(actions);
    }

    /// <summary>G18/1 — bounce rate &gt;10% su ≥10 invii nelle ultime 24 ore, per verticale.</summary>
    private async Task<List<string>> CheckBounceRateAsync(DateTime utcNow, HashSet<string> alreadyDisabled, CancellationToken cancellationToken)
    {
        var since = utcNow.AddHours(-24);
        var actions = new List<string>();

        var sentByVertical = await CountByVerticalAsync(ActivityType.EmailInviata, since, cancellationToken);
        var bouncedByVertical = await CountByVerticalAsync(ActivityType.EmailBounce, since, cancellationToken);

        foreach (var (verticalId, sentCount) in sentByVertical.Where(kv => kv.Value >= BounceMinSends))
        {
            var bouncedCount = bouncedByVertical.GetValueOrDefault(verticalId);
            var rate = (double)bouncedCount / sentCount;
            if (rate <= BounceRateThreshold)
            {
                continue;
            }

            var vertical = await verticalRepository.GetByIdAsync(verticalId, cancellationToken);
            if (vertical is null)
            {
                continue;
            }

            var scope = GuardrailService.VerticalScope(vertical.Key);
            if (alreadyDisabled.Contains(scope))
            {
                continue;
            }

            var reason = $"Bounce rate {bouncedCount}/{sentCount} ({rate:P0}) nelle ultime 24 ore per il verticale '{vertical.Key}', oltre la soglia del 10% (minimo {BounceMinSends} invii).";
            await DisableAndEscalateAsync(scope, vertical.Id, reason, cancellationToken);
            actions.Add(reason);
        }

        return actions;
    }

    /// <summary>G18/2 — ≥3 disiscrizioni in un giorno, globale (non per verticale).</summary>
    private async Task<List<string>> CheckUnsubscribesAsync(DateTime utcNow, HashSet<string> alreadyDisabled, CancellationToken cancellationToken)
    {
        if (alreadyDisabled.Contains(GuardrailService.GlobalScope))
        {
            return [];
        }

        var since = utcNow.AddHours(-24);
        var count = await dbContext.Contacts.CountAsync(c => c.UnsubscribedAt != null && c.UnsubscribedAt >= since, cancellationToken);
        if (count < UnsubscribeDailyThreshold)
        {
            return [];
        }

        var reason = $"{count} disiscrizioni nelle ultime 24 ore, oltre la soglia di {UnsubscribeDailyThreshold}.";
        await DisableAndEscalateAsync(GuardrailService.GlobalScope, null, reason, cancellationToken);
        return [reason];
    }

    /// <summary>G18/3 — ≥2 risposte classificate negative/ostili in un giorno, per verticale.</summary>
    private async Task<List<string>> CheckHostileRepliesAsync(DateTime utcNow, HashSet<string> alreadyDisabled, CancellationToken cancellationToken)
    {
        var since = utcNow.AddHours(-24);
        var actions = new List<string>();

        var verticalIds = await dbContext.Activities
            .Where(a => (a.Type == ActivityType.EmailRisposta || a.Type == ActivityType.DmRisposta)
                && a.Outcome == ActivityOutcome.Negativa && a.Timestamp >= since)
            .Join(dbContext.Contacts, a => a.ContactId, c => c.Id, (a, c) => c.VerticalId)
            .Where(verticalId => verticalId != null)
            .ToListAsync(cancellationToken);

        var byVertical = verticalIds.GroupBy(v => v!.Value).ToDictionary(g => g.Key, g => g.Count());

        foreach (var (verticalId, count) in byVertical.Where(kv => kv.Value >= HostileReplyDailyThreshold))
        {
            var vertical = await verticalRepository.GetByIdAsync(verticalId, cancellationToken);
            if (vertical is null)
            {
                continue;
            }

            var scope = GuardrailService.VerticalScope(vertical.Key);
            if (alreadyDisabled.Contains(scope))
            {
                continue;
            }

            var reason = $"{count} risposte classificate negative/ostili nelle ultime 24 ore per il verticale '{vertical.Key}' (soglia {HostileReplyDailyThreshold}).";
            await DisableAndEscalateAsync(scope, vertical.Id, reason, cancellationToken);
            actions.Add(reason);
        }

        return actions;
    }

    /// <summary>G18/4 — ≥5 fallimenti SMTP consecutivi, globale.</summary>
    private async Task<string?> CheckConsecutiveSmtpFailuresAsync(HashSet<string> alreadyDisabled, CancellationToken cancellationToken)
    {
        if (alreadyDisabled.Contains(GuardrailService.GlobalScope))
        {
            return null;
        }

        var consecutiveFailures = await sendJobQueue.GetConsecutiveSmtpFailureCountAsync(cancellationToken);
        if (consecutiveFailures < ConsecutiveSmtpFailureThreshold)
        {
            return null;
        }

        var reason = $"{consecutiveFailures} invii falliti consecutivi per errore SMTP, oltre la soglia di {ConsecutiveSmtpFailureThreshold}.";
        await DisableAndEscalateAsync(GuardrailService.GlobalScope, null, reason, cancellationToken);
        return reason;
    }

    /// <summary>
    /// G18/5 — reply rate a 7 giorni sceso sotto il 50% della media a 30 giorni, con ≥30 invii nei 30
    /// giorni (soglia sul campione della finestra più lunga, quella che stabilisce la baseline). Solo
    /// escalation, mai disabilitazione — "è un segnale, non un'emergenza".
    /// </summary>
    private async Task<string?> CheckReplyRateDropAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        var since30d = utcNow.AddDays(-30);
        var since7d = utcNow.AddDays(-7);

        var sent30d = await dbContext.Activities.CountAsync(a => a.Type == ActivityType.EmailInviata && a.Timestamp >= since30d, cancellationToken);
        if (sent30d < ReplyRateMinSends30d)
        {
            return null;
        }

        var sent7d = await dbContext.Activities.CountAsync(a => a.Type == ActivityType.EmailInviata && a.Timestamp >= since7d, cancellationToken);
        if (sent7d == 0)
        {
            return null;
        }

        var replies30d = await dbContext.Activities.CountAsync(a => a.Type == ActivityType.EmailRisposta && a.Timestamp >= since30d, cancellationToken);
        var rate30d = (double)replies30d / sent30d;
        if (rate30d <= 0)
        {
            return null;
        }

        var replies7d = await dbContext.Activities.CountAsync(a => a.Type == ActivityType.EmailRisposta && a.Timestamp >= since7d, cancellationToken);
        var rate7d = (double)replies7d / sent7d;
        if (rate7d >= rate30d * ReplyRateDropFraction)
        {
            return null;
        }

        var escalation = Escalation.Create(
            EscalationType.SogliaMetrica, EscalationSeverity.Decisione,
            $"Reply rate a 7 giorni ({rate7d:P1}) sceso sotto il 50% della media a 30 giorni ({rate30d:P1}).",
            $"Invii ultimi 7gg: {sent7d} ({replies7d} risposte). Invii ultimi 30gg: {sent30d} ({replies30d} risposte).",
            "Verificare se è un problema di copy/template, di targeting, o solo rumore statistico prima di intervenire — nessuna disabilitazione automatica su questo segnale.");
        await escalationRepository.AddAsync(escalation, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return $"Reply rate 7gg {rate7d:P1} vs media 30gg {rate30d:P1} (soglia 50%) — escalation aperta.";
    }

    /// <summary>
    /// Costo per risposta a 7gg oltre +50% rispetto alla media dei 30
    /// giorni **precedenti** quella finestra (giorni 8-37 fa, non sovrapposta ai 7gg correnti — altrimenti
    /// la baseline includerebbe il picco che si vuole rilevare), con almeno 10 risposte nella finestra a
    /// 7gg. Solo escalation, mai disabilitazione — stessa filosofia di G18/5.
    /// </summary>
    private async Task<string?> CheckCostPerReplySpikeAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        var since7d = utcNow.AddDays(-7);
        var since37d = utcNow.AddDays(-37);

        var replies7d = await dbContext.Activities.CountAsync(
            a => (a.Type == ActivityType.EmailRisposta || a.Type == ActivityType.DmRisposta) && a.Timestamp >= since7d, cancellationToken);
        if (replies7d < CostPerReplyMinReplies7d)
        {
            return null;
        }

        var repliesBaseline = await dbContext.Activities.CountAsync(
            a => (a.Type == ActivityType.EmailRisposta || a.Type == ActivityType.DmRisposta) && a.Timestamp >= since37d && a.Timestamp < since7d, cancellationToken);
        if (repliesBaseline == 0)
        {
            return null; // nessuna baseline calcolabile
        }

        var cost7d = await dbContext.AgentRuns
            .Where(r => r.StartedAt >= since7d)
            .SumAsync(r => (double?)r.EstimatedCostUnits, cancellationToken) ?? 0;
        var costBaseline = await dbContext.AgentRuns
            .Where(r => r.StartedAt >= since37d && r.StartedAt < since7d)
            .SumAsync(r => (double?)r.EstimatedCostUnits, cancellationToken) ?? 0;

        var costPerReply7d = cost7d / replies7d;
        var costPerReplyBaseline = costBaseline / repliesBaseline;
        if (costPerReplyBaseline <= 0 || costPerReply7d <= costPerReplyBaseline * CostPerReplySpikeFraction)
        {
            return null;
        }

        var escalation = Escalation.Create(
            EscalationType.SogliaMetrica, EscalationSeverity.Decisione,
            $"Costo per risposta a 7 giorni ({costPerReply7d:F2} unità) oltre il +50% della media dei 30 giorni precedenti ({costPerReplyBaseline:F2} unità).",
            $"Ultimi 7gg: {cost7d:F1} unità di costo, {replies7d} risposte. Finestra 8-37gg fa: {costBaseline:F1} unità, {repliesBaseline} risposte.",
            "Verificare se la ricerca sta costando più del previsto per risposta ottenuta (dossier troppo approfonditi, verticale poco reattivo) prima di continuare a spendere allo stesso ritmo.");
        await escalationRepository.AddAsync(escalation, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return $"Costo/risposta 7gg {costPerReply7d:F2} vs baseline {costPerReplyBaseline:F2} (soglia +50%) — escalation aperta.";
    }

    private async Task<Dictionary<Guid, int>> CountByVerticalAsync(ActivityType type, DateTime since, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Activities
            .Where(a => a.Type == type && a.Timestamp >= since)
            .Join(dbContext.Contacts, a => a.ContactId, c => c.Id, (a, c) => c.VerticalId)
            .Where(verticalId => verticalId != null)
            .ToListAsync(cancellationToken);

        return rows.GroupBy(v => v!.Value).ToDictionary(g => g.Key, g => g.Count());
    }

    /// <summary>Ogni disabilitazione automatica scrive i numeri esatti nel motivo, apre un'Escalation Urgente, mai un ripristino automatico (nessun tool/percorso di codice riabilita).</summary>
    private async Task DisableAndEscalateAsync(string scope, Guid? verticalId, string reason, CancellationToken cancellationToken)
    {
        await guardrailService.DisableAsync(scope, reason, "system:anomaly-detector", cancellationToken);

        var escalation = Escalation.Create(
            EscalationType.SogliaMetrica, EscalationSeverity.Urgente,
            $"Invii disabilitati automaticamente: {reason}",
            $"Scope: {scope}.",
            "Verificare la causa (dominio bruciato, lista sporca, problema del server SMTP, ecc.) prima di riattivare da /outreach o dalla env var — nessun ripristino automatico.",
            verticalId: verticalId);
        await escalationRepository.AddAsync(escalation, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
