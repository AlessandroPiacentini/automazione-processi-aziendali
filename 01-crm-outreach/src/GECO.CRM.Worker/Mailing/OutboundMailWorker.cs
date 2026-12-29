using System.Reflection;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Domain.Validation;
using GECO.CRM.Infrastructure.Anomalies;
using GECO.CRM.Infrastructure.Guardrails;
using GECO.CRM.Infrastructure.Health;
using GECO.CRM.Infrastructure.Mailing;
using Microsoft.Extensions.Options;

namespace GECO.CRM.Worker.Mailing;

/// <summary>
/// Consuma <see cref="SendJob"/> in coda a intervalli regolari, rispettando il tetto giornaliero di
/// warm-up e il delay casuale tra un invio e l'altro (stessa logica del mail-sender legacy, ora
/// automatica invece che a riga di comando).
/// </summary>
public class OutboundMailWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<OutboundWorkerOptions> options,
    ILogger<OutboundMailWorker> logger) : BackgroundService
{
    private readonly OutboundWorkerOptions _options = options.Value;
    private readonly string _instanceId = Guid.NewGuid().ToString("N");
    private static readonly string Version = typeof(OutboundMailWorker).Assembly.GetName().Version?.ToString() ?? "dev";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var status = "Ok";
            var summary = "Ciclo completato senza errori.";
            try
            {
                await ProcessQueueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Errore nel ciclo di invio outbound.");
                status = "Error";
                summary = ex.Message;
            }

            await RunAnomalyDetectionAsync(stoppingToken);
            await RecordHeartbeatAsync(status, summary, stoppingToken);
            await Task.Delay(TimeSpan.FromSeconds(_options.TickIntervalSeconds), stoppingToken);
        }
    }

    /// <summary>Un giro con scope proprio, separato da <see cref="ProcessQueueAsync"/>: quest'ultimo è chiamato direttamente dai test senza passare da <see cref="ExecuteAsync"/>, e non deve dipendere dal battito per funzionare.</summary>
    private async Task RecordHeartbeatAsync(string status, string summary, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var heartbeatService = scope.ServiceProvider.GetRequiredService<HeartbeatService>();
            await heartbeatService.RecordBeatAsync(
                nameof(OutboundMailWorker), _instanceId, status, summary, _options.TickIntervalSeconds, Version, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Errore nella registrazione del battito.");
        }
    }

    /// <summary>
    /// Gira al tick di
    /// questo worker (quello che possiede gli invii SMTP reali, da cui dipende uno dei controlli),
    /// non un nuovo BackgroundService con un proprio orario. Scope ed eccezioni separati da
    /// <see cref="ProcessQueueAsync"/> apposta: un errore nel rilevamento anomalie non deve mai
    /// contaminare lo stato "Ok/Error" del battito del ciclo di invio, sono due responsabilità distinte.
    /// </summary>
    private async Task RunAnomalyDetectionAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var detector = scope.ServiceProvider.GetRequiredService<AnomalyDetector>();
            var result = await detector.RunAsync(DateTime.UtcNow, cancellationToken);
            foreach (var action in result.Actions)
            {
                logger.LogWarning("Anomalia rilevata: {Action}", action);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Errore nel rilevamento anomalie.");
        }
    }

    /// <summary>
    /// Pubblico (non private) apposta: esegue un giro di coda su richiesta, invocabile sia dal ciclo
    /// di <see cref="ExecuteAsync"/> sia direttamente dai test — questi ultimi si sono dimostrati
    /// instabili passando da <c>StartAsync</c>/polling su BackgroundService in coda a suite di test
    /// molto lunghe (anche con timeout fino a 60s), per motivi di scheduling del thread pool estranei
    /// alla logica qui dentro; chiamare questo metodo direttamente è deterministico.
    /// </summary>
    public async Task ProcessQueueAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var queue = scope.ServiceProvider.GetRequiredService<ISendJobQueue>();
        var contactRepository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var templateRepository = scope.ServiceProvider.GetRequiredService<ITemplateRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var guardrailService = scope.ServiceProvider.GetRequiredService<IGuardrailService>();
        var guardrailEvaluator = scope.ServiceProvider.GetRequiredService<GuardrailEvaluator>();
        var forbiddenPhraseRepository = scope.ServiceProvider.GetRequiredService<IForbiddenPhraseRepository>();
        var escalationRepository = scope.ServiceProvider.GetRequiredService<IEscalationRepository>();
        var sequenceRepository = scope.ServiceProvider.GetRequiredService<ISequenceRepository>();

        // Kill switch, controllo 1/2: a inizio giro, scope globale soltanto — quello per
        // verticale si valuta per-job più sotto, appena si conosce il contatto. Se disabilitato i job
        // restano InCoda: nessun MarkFailed, nessuna coda "che sembra guasta".
        if (!await guardrailService.IsSendingEnabledAsync(null, cancellationToken))
        {
            logger.LogWarning("Invii disabilitati (kill switch globale): nessun invio in questo giro, i job restano in coda.");
            return;
        }

        var sentToday = await queue.CountSentSinceAsync(DateTime.UtcNow.Date, cancellationToken);
        var sentProbableToday = await guardrailEvaluator.CountProbableEmailsSentTodayAsync(DateTime.UtcNow, cancellationToken);
        var remainingCapacity = _options.DailyCap - sentToday;
        if (remainingCapacity <= 0)
        {
            logger.LogInformation("Tetto giornaliero raggiunto ({SentToday}/{DailyCap}), nessun invio in questo giro.", sentToday, _options.DailyCap);
            return;
        }

        var jobs = await queue.GetPendingAsync(remainingCapacity, cancellationToken);
        if (jobs.Count == 0)
        {
            return;
        }

        logger.LogInformation("Elaboro {Count} SendJob (dry-run={DryRun}).", jobs.Count, _options.DryRun);

        SmtpMailer? mailer = null;
        if (!_options.DryRun)
        {
            mailer = scope.ServiceProvider.GetRequiredService<SmtpMailer>();
            await mailer.ConnectAsync(cancellationToken);
        }

        try
        {
            for (var i = 0; i < jobs.Count; i++)
            {
                // Kill switch, controllo 2/2: di nuovo prima di ogni singolo invio, non solo a inizio
                // giro — un ciclo dura fino a ~30 minuti (25 × 75s), fermarsi solo all'inizio
                // lascerebbe partire invii per mezz'ora dopo una disabilitazione a metà giro.
                if (!await guardrailService.IsSendingEnabledAsync(null, cancellationToken))
                {
                    logger.LogWarning("Invii disabilitati a metà giro (kill switch globale): {Remaining} job restano in coda.", jobs.Count - i);
                    break;
                }

                var job = jobs[i];
                var wasProbable = await ProcessJobAsync(
                    job, mailer, contactRepository, templateRepository, guardrailService, guardrailEvaluator,
                    forbiddenPhraseRepository, escalationRepository, sequenceRepository, unitOfWork, sentToday, sentProbableToday, cancellationToken);
                if (job.Status == SendStatus.Inviata)
                {
                    sentToday++;
                    if (wasProbable)
                    {
                        sentProbableToday++;
                    }
                }

                if (i < jobs.Count - 1)
                {
                    var delayMs = Random.Shared.Next(_options.MinDelayMs, _options.MaxDelayMs + 1);
                    logger.LogInformation("Attesa {DelaySeconds}s prima del prossimo invio…", delayMs / 1000);
                    await Task.Delay(delayMs, cancellationToken);
                }
            }
        }
        finally
        {
            if (mailer is not null)
            {
                await mailer.DisposeAsync();
            }
        }
    }

    /// <returns>Vero se l'email del contatto era EmailStatus.Probabile — usato dal chiamante per aggiornare il contatore ProbableEmailDailyCap solo sugli invii riusciti.</returns>
    private async Task<bool> ProcessJobAsync(
        SendJob job,
        SmtpMailer? mailer,
        IContactRepository contactRepository,
        ITemplateRepository templateRepository,
        IGuardrailService guardrailService,
        GuardrailEvaluator guardrailEvaluator,
        IForbiddenPhraseRepository forbiddenPhraseRepository,
        IEscalationRepository escalationRepository,
        ISequenceRepository sequenceRepository,
        IUnitOfWork unitOfWork,
        int sentToday,
        int sentProbableToday,
        CancellationToken cancellationToken)
    {
        // includeActivities: true è necessario, non solo comodo — Contact.MarkEmailSent aggiunge una
        // nuova Activity alla collezione; su un Contact già tracciato ma con la navigazione non
        // caricata, EF non riconosce sempre il nuovo elemento come "Added" e prova un UPDATE (0 righe
        // toccate → DbUpdateConcurrencyException). Con la collezione caricata il tracking è corretto.
        var contact = await contactRepository.GetByIdAsync(job.ContactId, includeActivities: true, cancellationToken);
        if (contact is null)
        {
            job.MarkFailed("Contatto non trovato.");
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return false;
        }
        var wasProbable = contact.EmailStatus == EmailStatus.Probabile;

        // Kill switch di verticale: il contatto è la prima cosa nota che porta a un VerticalId, quindi
        // il controllo per-verticale vive qui (IsSendingEnabledAsync ri-verifica anche il globale, non
        // è un problema chiamarlo due volte per job — un SELECT in più contro un invio email reale).
        // Nessun MarkFailed: il job resta InCoda, si riprova al prossimo giro.
        if (!await guardrailService.IsSendingEnabledAsync(contact.VerticalId, cancellationToken))
        {
            logger.LogInformation("Invii disabilitati per il verticale del contatto {ContactId}: job lasciato in coda.", contact.Id);
            return wasProbable;
        }

        if (contact.Unsubscribed)
        {
            job.MarkFailed("Contatto disiscritto: invio annullato.");
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return wasProbable;
        }

        if (string.IsNullOrWhiteSpace(contact.Email))
        {
            job.MarkFailed("Contatto senza email.");
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return wasProbable;
        }

        // Guard-rail G2/G3/G5/G7/G10/G15/G16/G17 — un blocco qui di norma non fallisce
        // il job (resta InCoda, si ritenta al giro successivo); solo un EmailStatus irrecuperabile
        // (G7) è Terminal e va Fallita — verdict.Terminal lo distingue.
        var thresholds = new GuardrailThresholds(
            _options.DailyCap, sentToday, _options.PerDomainWeeklyCap, _options.PerCompanyActiveContactsCap,
            _options.QuietHoursStart, _options.QuietHoursEnd, _options.SendOnWeekends, _options.TimeZoneId,
            _options.PerContactWindowDays, _options.MaxTouchesPerContact,
            _options.ProbableEmailDailyCap, sentProbableToday);
        var verdict = await guardrailEvaluator.EvaluateAsync(contact, thresholds, DateTime.UtcNow, cancellationToken);
        if (!verdict.Allowed)
        {
            if (verdict.Terminal)
            {
                job.MarkFailed(verdict.Detail ?? verdict.BlockedBy!);
                logger.LogInformation("Job {JobId} fallito da {BlockedBy}: {Detail}", job.Id, verdict.BlockedBy, verdict.Detail);
            }
            else
            {
                job.MarkBlocked(verdict.BlockedBy!);
                logger.LogInformation("Job {JobId} bloccato da {BlockedBy}: {Detail}", job.Id, verdict.BlockedBy, verdict.Detail);
            }
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return wasProbable;
        }

        var template = await templateRepository.GetByKeyAsync(job.TemplateKey, cancellationToken);
        if (template is null)
        {
            job.MarkFailed($"Template '{job.TemplateKey}' non trovato.");
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return wasProbable;
        }

        var unsubscribeUrl = $"{_options.PublicBaseUrl.TrimEnd('/')}/unsubscribe/{contact.Id}";
        var rendered = TemplateRenderer.Render(template, contact, unsubscribeUrl);

        // G11: sul testo RENDERIZZATO finale, non sul template con segnaposto — il rendering
        // può introdurre la frase anche se non era nel template grezzo giudicato prima. Controllato
        // anche in dry-run: un job bloccato qui non deve mai arrivare a un invio reale al giro dopo.
        var activePhrases = (await forbiddenPhraseRepository.GetActiveAsync(contact.VerticalId, cancellationToken)).Select(p => p.Phrase).ToList();
        var match = PhraseChecker.FindMatch($"{rendered.Subject}\n{rendered.HtmlBody}", activePhrases);
        if (match is not null)
        {
            job.MarkBlocked("ForbiddenPhrase");
            var escalation = Escalation.Create(
                EscalationType.Tracciamento, EscalationSeverity.Decisione,
                $"Messaggio bloccato: contiene la frase vietata \"{match}\".",
                $"Contatto {contact.Id}, template '{job.TemplateKey}'. Oggetto renderizzato: {rendered.Subject}",
                "Correggere il template (o l'angolo che lo genera) oppure disattivare la voce di blacklist da /impostazioni se non è più pertinente.",
                contactId: contact.Id, verticalId: contact.VerticalId);
            await escalationRepository.AddAsync(escalation, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            logger.LogWarning("Job {JobId} bloccato da ForbiddenPhrase (\"{Phrase}\"): escalation {EscalationId} aperta.", job.Id, match, escalation.Id);
            return wasProbable;
        }

        if (mailer is null)
        {
            logger.LogInformation("[dry-run] → {Email} ({FullName}) | Oggetto: {Subject}", contact.Email, contact.FullName, rendered.Subject);
            return wasProbable;
        }

        try
        {
            var wasNuovoBeforeSend = contact.Stage == Stage.Nuovo;

            var message = mailer.BuildMessage(contact.Email, rendered, ResolveLogoPath());
            await mailer.SendAsync(message, cancellationToken);

            contact.MarkEmailSent(job.TemplateKey);
            job.MarkSent();
            logger.LogInformation("Inviata a {Email}.", contact.Email);

            // Iscrizione automatica: solo il PRIMO invio (quello che ha appena portato
            // Nuovo→Contattato) apre un'iscrizione, mai i successivi. CurrentStep=1 già consumato: il
            // passo 1 è proprio questo invio appena fatto, iscriverlo al passo 0 gli manderebbe subito
            // lo stesso messaggio una seconda volta (la IdempotencyKey non protegge: sequenceStepOrder
            // è diverso). Un job già generato dal motore di sequenza (job.EnrollmentId non null) non
            // può mai innescare questo ramo: a quel punto lo Stage è già Contattato da tempo.
            if (wasNuovoBeforeSend && job.EnrollmentId is null && contact.VerticalId is not null)
            {
                var activeSequence = await sequenceRepository.GetActiveSequenceForVerticalAsync(contact.VerticalId.Value, cancellationToken);
                if (activeSequence is not null)
                {
                    var alreadyEnrolled = await sequenceRepository.GetActiveEnrollmentForContactAsync(contact.Id, cancellationToken);
                    if (alreadyEnrolled is null)
                    {
                        var stepTwo = activeSequence.Steps.SingleOrDefault(s => s.Order == 2);
                        var nextStepDueAt = stepTwo is not null ? DateTime.UtcNow.AddDays(stepTwo.DelayDays) : (DateTime?)null;
                        var enrollment = SequenceEnrollment.Create(contact.Id, activeSequence.Id, currentStep: 1, nextStepDueAt: nextStepDueAt);
                        await sequenceRepository.AddEnrollmentAsync(enrollment, cancellationToken);
                        logger.LogInformation("Contatto {ContactId} iscritto automaticamente alla sequenza '{SequenceKey}'.", contact.Id, activeSequence.Key);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // Prefisso "SMTP: ": distingue un vero fallimento di invio (usato dall'AnomalyDetector
            // per contare i fallimenti SMTP consecutivi) dagli altri MarkFailed di questo metodo (contatto
            // non trovato, disiscritto, senza email, template mancante), che non hanno mai raggiunto il mailer.
            job.MarkFailed($"SMTP: {ex.Message}");
            logger.LogError(ex, "Invio fallito per {Email}.", contact.Email);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return wasProbable;
    }

    private string ResolveLogoPath() =>
        _options.LogoPath ?? Path.Combine(AppContext.BaseDirectory, "assets", "geco-logo.png");
}
