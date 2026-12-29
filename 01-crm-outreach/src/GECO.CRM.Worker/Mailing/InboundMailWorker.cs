using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Health;
using GECO.CRM.Infrastructure.Mailing;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace GECO.CRM.Worker.Mailing;

public sealed class InboundWorkerOptions
{
    public int TickIntervalSeconds { get; set; } = 300;

    /// <summary>Ignora la posta consegnata prima di questa data: un CRM nuovo non deve importare lo storico della casella (di altre campagne).</summary>
    public DateTime? IgnoreBefore { get; set; }
}

/// <summary>
/// Automatizza quello che oggi Alessandro fa a mano: legge IMAP a intervalli regolari, riconosce i
/// DSN di bounce (via <see cref="BounceParser"/>) e le risposte dei prospect, aggiorna il Contact
/// corrispondente. Idempotente per UID IMAP — un messaggio già visto non viene mai riprocessato,
/// nemmeno a cavallo di un riavvio (lo stato vive nel DB, non in memoria).
/// </summary>
public class InboundMailWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<ImapOptions> imapOptions,
    IOptions<InboundWorkerOptions> options,
    ILogger<InboundMailWorker> logger) : BackgroundService
{
    private readonly ImapOptions _imap = imapOptions.Value;
    private readonly InboundWorkerOptions _options = options.Value;
    private readonly string _instanceId = Guid.NewGuid().ToString("N");
    private static readonly string Version = typeof(InboundMailWorker).Assembly.GetName().Version?.ToString() ?? "dev";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var status = "Ok";
            var summary = "Ciclo completato senza errori.";
            try
            {
                await ProcessInboxAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Errore nel ciclo di ingest IMAP.");
                status = "Error";
                summary = ex.Message;
            }

            await RecordHeartbeatAsync(status, summary, stoppingToken);
            await Task.Delay(TimeSpan.FromSeconds(_options.TickIntervalSeconds), stoppingToken);
        }
    }

    private async Task RecordHeartbeatAsync(string status, string summary, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var heartbeatService = scope.ServiceProvider.GetRequiredService<HeartbeatService>();
            await heartbeatService.RecordBeatAsync(
                nameof(InboundMailWorker), _instanceId, status, summary, _options.TickIntervalSeconds, Version, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Errore nella registrazione del battito.");
        }
    }

    private async Task ProcessInboxAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var inboundRepository = scope.ServiceProvider.GetRequiredService<IInboundMessageRepository>();
        var contactRepository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        using var imap = new ImapClient();
        await imap.ConnectAsync(_imap.Host, _imap.Port, SecureSocketOptions.SslOnConnect, cancellationToken);
        await imap.AuthenticateAsync(_imap.User, _imap.Password, cancellationToken);

        var inbox = imap.Inbox;
        await inbox.OpenAsync(FolderAccess.ReadOnly, cancellationToken);

        var search = _options.IgnoreBefore is { } since ? SearchQuery.DeliveredAfter(since) : SearchQuery.All;
        var uids = await inbox.SearchAsync(search, cancellationToken);
        var processedCount = 0;

        foreach (var uid in uids)
        {
            if (await inboundRepository.ExistsByImapUidAsync(uid.Id, cancellationToken))
            {
                continue;
            }

            var message = await inbox.GetMessageAsync(uid, cancellationToken);
            await ProcessMessageAsync(message, uid, contactRepository, inboundRepository, unitOfWork, cancellationToken);
            processedCount++;
        }

        await imap.DisconnectAsync(true, cancellationToken);

        if (processedCount > 0)
        {
            logger.LogInformation("Ingest IMAP: {Count} nuovi messaggi processati.", processedCount);
        }
    }

    /// <summary>
    /// Pubblico (non privato): la logica di riconoscimento bounce/risposta su un messaggio già
    /// ottenuto è un'unità testabile a sé — i test la esercitano con un MimeMessage costruito a
    /// mano, senza dover passare da un server IMAP reale (vedi InboundMailWorkerTests).
    /// </summary>
    public async Task ProcessMessageAsync(
        MimeMessage message,
        UniqueId uid,
        IContactRepository contactRepository,
        IInboundMessageRepository inboundRepository,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        var receivedAt = message.Date == default ? DateTime.UtcNow : message.Date.UtcDateTime;
        var bounce = BounceParser.Parse(message);

        if (bounce.RecipientEmail is not null)
        {
            // Soft (4.x, temporaneo — mailbox piena, greylisting) va tracciato ma non marca l'indirizzo
            // non valido: solo Hard (5.x, fallimento permanente) porta EmailStatus a Bounced.
            var bounceType = bounce.IsHardBounce ? BounceType.Hard : BounceType.Soft;
            var bouncedContact = await contactRepository.FindByEmailAsync(bounce.RecipientEmail, cancellationToken);
            if (bouncedContact is not null)
            {
                bouncedContact.MarkBounced(bounce.DiagnosticCode ?? bounce.StatusCode, bounceType);
            }
            else
            {
                logger.LogWarning("Bounce ({BounceType}) per '{Email}' senza contatto corrispondente nel CRM.", bounceType, bounce.RecipientEmail);
            }

            var bounceRecord = InboundMessage.Create(
                fromAddress: bounce.RecipientEmail,
                rawContent: message.ToString(),
                type: InboundMessageType.Bounce,
                receivedAt: receivedAt,
                contactId: bouncedContact?.Id,
                subject: message.Subject,
                imapMessageId: message.MessageId,
                imapUid: uid.Id);
            await inboundRepository.AddAsync(bounceRecord, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        if (IsAutoSubmitted(message))
        {
            // Fuori sede/auto-reply: audit senza toccare il contatto (mai inferire una risposta da un auto-responder).
            var autoRecord = InboundMessage.Create(
                fromAddress: GetFromAddress(message) ?? "sconosciuto",
                rawContent: message.ToString(),
                type: InboundMessageType.Unknown,
                receivedAt: receivedAt,
                subject: message.Subject,
                imapMessageId: message.MessageId,
                imapUid: uid.Id);
            await inboundRepository.AddAsync(autoRecord, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        var fromAddress = GetFromAddress(message);
        var repliedContact = fromAddress is null ? null : await contactRepository.FindByEmailAsync(fromAddress, cancellationToken);

        if (repliedContact is not null)
        {
            var text = GetPlainTextBody(message) ?? message.Subject ?? string.Empty;
            // Euristica best-effort, sempre sovrascrivibile a mano dall'UI/MCP.
            repliedContact.RecordReply(text, ReplyOutcomeClassifier.Classify(text));
        }

        var replyRecord = InboundMessage.Create(
            fromAddress: fromAddress ?? "sconosciuto",
            rawContent: message.ToString(),
            type: repliedContact is not null ? InboundMessageType.Reply : InboundMessageType.Unknown,
            receivedAt: receivedAt,
            contactId: repliedContact?.Id,
            subject: message.Subject,
            imapMessageId: message.MessageId,
            imapUid: uid.Id);
        await inboundRepository.AddAsync(replyRecord, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static bool IsAutoSubmitted(MimeMessage message) =>
        message.Headers.Contains("Auto-Submitted") &&
        !string.Equals(message.Headers["Auto-Submitted"], "no", StringComparison.OrdinalIgnoreCase);

    private static string? GetFromAddress(MimeMessage message) => message.From.Mailboxes.FirstOrDefault()?.Address;

    private static string? GetPlainTextBody(MimeMessage message) => message.TextBody ?? message.HtmlBody;
}
