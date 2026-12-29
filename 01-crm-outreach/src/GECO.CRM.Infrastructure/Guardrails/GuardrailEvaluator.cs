using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Domain.Validation;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Guardrails;

/// <summary>
/// I guard-rail G1-G3/G5/G7/G10/G15/G16/G17 (elenco in docs/architettura.md) — **una classe
/// sola**: nessuna logica di cap/quiet-hours/esclusione/deliverability sparsa nel
/// Worker, solo chiamate a <see cref="EvaluateAsync"/>. <paramref name="utcNow"/> è un parametro
/// esplicito (non <c>DateTime.UtcNow</c> letto internamente) apposta per rendere testabile in modo
/// deterministico il calcolo delle quiet hours attraverso il cambio ora legale/solare.
/// </summary>
public class GuardrailEvaluator(CrmDbContext dbContext, IPlaybookRepository playbookRepository)
{
    private static readonly Stage[] ExclusionStages = [Stage.CallFissata, Stage.Vinto, Stage.Perso, Stage.NonInTarget];

    /// <summary>Oltre questo numero di bounce hard negli ultimi 90 giorni su un dominio, solo email Verificata passano (G15).</summary>
    private const int QuarantineHardBounceThreshold = 2;
    private const int QuarantineWindowDays = 90;

    public async Task<GuardrailVerdict> EvaluateAsync(
        Contact contact, GuardrailThresholds thresholds, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        if (thresholds.SentToday >= thresholds.DailyCap)
        {
            return GuardrailVerdict.Block("DailyCap", $"Tetto giornaliero raggiunto ({thresholds.SentToday}/{thresholds.DailyCap}).", utcNow.Date.AddDays(1));
        }

        if (ExclusionStages.Contains(contact.Stage))
        {
            return GuardrailVerdict.Block("ExclusionStage", $"Il contatto è in stage {contact.Stage}, escluso dagli invii (G16).");
        }

        if (contact.AziendaId is { } aziendaId)
        {
            var azienda = await dbContext.Aziende.AsNoTracking().FirstOrDefaultAsync(a => a.Id == aziendaId, cancellationToken);
            if (azienda is { Status: AziendaStatus.Cliente })
            {
                return GuardrailVerdict.Block("AziendaCliente", $"L'azienda '{azienda.Name}' è già cliente (G16).");
            }
        }

        var emailStatusVerdict = await EvaluateEmailStatusAsync(contact, thresholds, utcNow, cancellationToken);
        if (emailStatusVerdict is not null)
        {
            return emailStatusVerdict;
        }

        var quietHoursVerdict = EvaluateQuietHours(thresholds, utcNow);
        if (quietHoursVerdict is not null)
        {
            return quietHoursVerdict;
        }

        var domain = ExtractDomain(contact.Email);
        if (domain is not null)
        {
            var since = utcNow.AddDays(-7);
            var sentToDomain = await dbContext.Activities.AsNoTracking()
                .Where(a => a.Type == ActivityType.EmailInviata && a.Timestamp >= since)
                .Join(dbContext.Contacts.AsNoTracking(), a => a.ContactId, c => c.Id, (a, c) => c.Email)
                .CountAsync(email => email != null && email.ToLower().EndsWith("@" + domain), cancellationToken);

            if (sentToDomain >= thresholds.PerDomainWeeklyCap)
            {
                return GuardrailVerdict.Block(
                    "PerDomainWeeklyCap", $"Dominio '{domain}': {sentToDomain}/{thresholds.PerDomainWeeklyCap} invii negli ultimi 7 giorni.", since.AddDays(7));
            }
        }

        // Cap per azienda: si applica solo a un contatto ancora Nuovo — un contatto già "arruolato"
        // (Stage oltre Nuovo) è già stato conteggiato in passato, ri-bloccarlo ora impedirebbe i
        // follow-up ai contatti già avviati, che è l'opposto dell'intento del cap (G3).
        if (contact.AziendaId is { } aziendaId2 && contact.Stage == Stage.Nuovo)
        {
            var activeCount = await dbContext.Contacts.AsNoTracking()
                .CountAsync(c => c.AziendaId == aziendaId2 && c.Id != contact.Id && c.Stage != Stage.Nuovo && !ExclusionStages.Contains(c.Stage), cancellationToken);

            if (activeCount >= thresholds.PerCompanyActiveContactsCap)
            {
                return GuardrailVerdict.Block(
                    "PerCompanyActiveContactsCap", $"Già {activeCount} persone attive in questa azienda (cap {thresholds.PerCompanyActiveContactsCap}, G3).");
            }
        }

        var lastTouch = await dbContext.Activities.AsNoTracking()
            .Where(a => a.ContactId == contact.Id && a.Type == ActivityType.EmailInviata)
            .OrderByDescending(a => a.Timestamp)
            .Select(a => (DateTime?)a.Timestamp)
            .FirstOrDefaultAsync(cancellationToken);

        if (lastTouch is { } last)
        {
            var nextAllowed = last.AddDays(thresholds.PerContactWindowDays);
            if (utcNow < nextAllowed)
            {
                return GuardrailVerdict.Block("PerContactWindow", $"Ultimo tocco il {last:g}, prossimo consentito dal {nextAllowed:g} (G10).", nextAllowed);
            }

            var touches = await dbContext.Activities.AsNoTracking()
                .CountAsync(a => a.ContactId == contact.Id && a.Type == ActivityType.EmailInviata, cancellationToken);
            if (touches >= thresholds.MaxTouchesPerContact)
            {
                return GuardrailVerdict.Block("MaxTouchesPerContact", $"Già {touches}/{thresholds.MaxTouchesPerContact} tocchi email per questo contatto (G17).");
            }
        }

        return GuardrailVerdict.Allow();
    }

    /// <summary>G7 (gate sullo stato email) + G15 (quarantena dominio).</summary>
    private async Task<GuardrailVerdict?> EvaluateEmailStatusAsync(
        Contact contact, GuardrailThresholds thresholds, DateTime utcNow, CancellationToken cancellationToken)
    {
        if (contact.EmailStatus is EmailStatus.DaReperire or EmailStatus.NonValida or EmailStatus.Bounced)
        {
            return GuardrailVerdict.Reject("EmailStatus", $"Email in stato {contact.EmailStatus}, non inviabile (G7).");
        }

        var domain = ExtractDomain(contact.Email);
        if (domain is not null)
        {
            var hardBounces = await CountHardBouncesForDomainAsync(domain, utcNow, cancellationToken);
            if (hardBounces > QuarantineHardBounceThreshold && contact.EmailStatus != EmailStatus.Verificata)
            {
                return GuardrailVerdict.Block(
                    "DomainQuarantine",
                    $"Dominio '{domain}' in quarantena ({hardBounces} bounce hard negli ultimi {QuarantineWindowDays} giorni): solo email Verificata passano (G15).");
            }
        }

        if (contact.EmailStatus == EmailStatus.Probabile)
        {
            if (contact.VerticalId is null)
            {
                return GuardrailVerdict.Block("ProbableEmailNotAllowed", "Email Probabile su un contatto senza verticale: nessun playbook da cui leggere 'consenti_email_probabili'.");
            }

            var playbook = await playbookRepository.GetActivePlaybookAsync(contact.VerticalId.Value, cancellationToken);
            if (!PlaybookValidator.AllowsProbableEmails(playbook?.ContentJson))
            {
                return GuardrailVerdict.Block("ProbableEmailNotAllowed", "Il playbook del verticale non consente email Probabile (soglie.consenti_email_probabili).");
            }

            if (thresholds.SentProbableToday >= thresholds.ProbableEmailDailyCap)
            {
                return GuardrailVerdict.Block(
                    "ProbableEmailDailyCap", $"Tetto email Probabile raggiunto ({thresholds.SentProbableToday}/{thresholds.ProbableEmailDailyCap}).", utcNow.Date.AddDays(1));
            }
        }

        return null;
    }

    private async Task<int> CountHardBouncesForDomainAsync(string domain, DateTime utcNow, CancellationToken cancellationToken)
    {
        var since = utcNow.AddDays(-QuarantineWindowDays);
        return await dbContext.Activities.AsNoTracking()
            .Where(a => a.Type == ActivityType.EmailBounce && a.BounceType == BounceType.Hard && a.Timestamp >= since)
            .Join(dbContext.Contacts.AsNoTracking(), a => a.ContactId, c => c.Id, (a, c) => c.Email)
            .CountAsync(email => email != null && email.ToLower().EndsWith("@" + domain), cancellationToken);
    }

    /// <summary>Domini attualmente in quarantena (G15) — per la UI (/outreach, tab Bounce) e outreach_stats, non solo per la decisione per-job.</summary>
    public async Task<IReadOnlyList<string>> GetQuarantinedDomainsAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var since = utcNow.AddDays(-QuarantineWindowDays);
        var domainsWithHardBounces = await dbContext.Activities.AsNoTracking()
            .Where(a => a.Type == ActivityType.EmailBounce && a.BounceType == BounceType.Hard && a.Timestamp >= since)
            .Join(dbContext.Contacts.AsNoTracking(), a => a.ContactId, c => c.Id, (a, c) => c.Email)
            .Where(email => email != null)
            .ToListAsync(cancellationToken);

        return domainsWithHardBounces
            .Select(email => ExtractDomain(email))
            .Where(domain => domain is not null)
            .GroupBy(domain => domain)
            .Where(g => g.Count() > QuarantineHardBounceThreshold)
            .Select(g => g.Key!)
            .OrderBy(domain => domain, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Chiamato una volta per giro dal Worker per costruire GuardrailThresholds.SentProbableToday — join sullo stato email CORRENTE del contatto, non uno storico: stessa approssimazione dichiarata già in PerDomainWeeklyCap.</summary>
    public async Task<int> CountProbableEmailsSentTodayAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var since = utcNow.Date;
        return await dbContext.Activities.AsNoTracking()
            .Where(a => a.Type == ActivityType.EmailInviata && a.Timestamp >= since)
            .Join(dbContext.Contacts.AsNoTracking(), a => a.ContactId, c => c.Id, (a, c) => c.EmailStatus)
            .CountAsync(status => status == EmailStatus.Probabile, cancellationToken);
    }

    private static GuardrailVerdict? EvaluateQuietHours(GuardrailThresholds thresholds, DateTime utcNow)
    {
        TimeZoneInfo timeZone;
        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(thresholds.TimeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            timeZone = TimeZoneInfo.Utc;
        }

        var local = TimeZoneInfo.ConvertTimeFromUtc(utcNow, timeZone);

        if (!thresholds.SendOnWeekends && local.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            return GuardrailVerdict.Block("QuietHours", $"Weekend ({local.DayOfWeek}), invii non previsti (G5).", NextWindowStartUtc(local, thresholds, timeZone));
        }

        if (local.Hour < thresholds.QuietHoursStart || local.Hour >= thresholds.QuietHoursEnd)
        {
            return GuardrailVerdict.Block(
                "QuietHours", $"Fuori orario consentito ({thresholds.QuietHoursStart}-{thresholds.QuietHoursEnd}, ora locale attuale {local:t}) (G5).",
                NextWindowStartUtc(local, thresholds, timeZone));
        }

        return null;
    }

    private static DateTime NextWindowStartUtc(DateTime localNow, GuardrailThresholds thresholds, TimeZoneInfo timeZone)
    {
        var nextDay = localNow.Hour >= thresholds.QuietHoursEnd ? localNow.Date.AddDays(1) : localNow.Date;
        var candidate = nextDay.AddHours(thresholds.QuietHoursStart);

        while (!thresholds.SendOnWeekends && candidate.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            candidate = candidate.AddDays(1);
        }

        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(candidate, DateTimeKind.Unspecified), timeZone);
    }

    private static string? ExtractDomain(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }
        var atIndex = email.LastIndexOf('@');
        return atIndex < 0 || atIndex == email.Length - 1 ? null : email[(atIndex + 1)..].ToLowerInvariant();
    }
}
