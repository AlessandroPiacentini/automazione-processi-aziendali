using GECO.CRM.Infrastructure.Mailing;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace GECO.CRM.Worker.Mailing;

/// <summary>
/// Trasporto SMTP/IMAP — porting diretto di <c>Outreach/mail-sender/Program.cs</c> (riconnessione su
/// session-limit del provider, copia in Posta Inviata via IMAP, entrambe best-effort come nell'originale).
/// Un'istanza = una sessione di invio (connette all'inizio del giro, disconnette alla fine).
/// </summary>
public sealed class SmtpMailer(
    IOptions<SmtpOptions> smtpOptions,
    IOptions<ImapOptions> imapOptions,
    ILogger<SmtpMailer> logger) : IAsyncDisposable
{
    private readonly SmtpOptions _smtp = smtpOptions.Value;
    private readonly ImapOptions _imap = imapOptions.Value;
    private SmtpClient? _smtpClient;
    private ImapClient? _imapClient;
    private IMailFolder? _sentFolder;

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        _smtpClient = new SmtpClient();
        await _smtpClient.ConnectAsync(_smtp.Host, _smtp.Port, SecureSocketOption(), cancellationToken);
        await _smtpClient.AuthenticateAsync(_smtp.User, _smtp.Password, cancellationToken);

        try
        {
            _imapClient = new ImapClient();
            await _imapClient.ConnectAsync(_imap.Host, _imap.Port, SecureSocketOptions.SslOnConnect, cancellationToken);
            await _imapClient.AuthenticateAsync(_imap.User, _imap.Password, cancellationToken);
            _sentFolder = await ResolveSentFolderAsync(_imapClient, _imap.SentFolderName);
            if (_sentFolder is not null)
            {
                await _sentFolder.OpenAsync(FolderAccess.ReadWrite, cancellationToken);
            }
            else
            {
                logger.LogWarning("Cartella 'Posta Inviata' non trovata via IMAP: le email partono comunque, ma non verrà salvata una copia locale.");
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Connessione IMAP fallita: le email partono comunque via SMTP, ma non verrà salvata una copia in Posta Inviata.");
        }
    }

    public MimeMessage BuildMessage(string toAddress, TemplateRenderer.RenderedEmail rendered, string? logoPath)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_smtp.FromName, _smtp.FromAddress));
        if (!string.IsNullOrWhiteSpace(_smtp.ReplyToAddress))
        {
            message.ReplyTo.Add(new MailboxAddress(_smtp.FromName, _smtp.ReplyToAddress));
        }
        message.To.Add(MailboxAddress.Parse(toAddress));
        message.Subject = rendered.Subject;

        var builder = new BodyBuilder { HtmlBody = rendered.HtmlBody, TextBody = rendered.PlainTextBody };
        if (!string.IsNullOrWhiteSpace(logoPath) && File.Exists(logoPath))
        {
            var image = builder.LinkedResources.Add(logoPath);
            image.ContentId = "geco-logo";
        }
        message.Body = builder.ToMessageBody();
        return message;
    }

    public async Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        if (_smtpClient is null)
        {
            throw new InvalidOperationException("Chiamare ConnectAsync prima di SendAsync.");
        }

        try
        {
            await _smtpClient.SendAsync(message, cancellationToken);
        }
        catch (Exception ex) when (ex.Message.Contains("session limit", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("too many", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation("Limite di sessione SMTP raggiunto lato del provider, riconnessione…");
            try { await _smtpClient.DisconnectAsync(true, cancellationToken); } catch { /* connessione già chiusa lato server */ }
            await _smtpClient.ConnectAsync(_smtp.Host, _smtp.Port, SecureSocketOption(), cancellationToken);
            await _smtpClient.AuthenticateAsync(_smtp.User, _smtp.Password, cancellationToken);
            await _smtpClient.SendAsync(message, cancellationToken);
        }

        if (_sentFolder is not null)
        {
            try
            {
                await _sentFolder.AppendAsync(message, MessageFlags.Seen, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Copia in Posta Inviata fallita per {Message}.", message.MessageId);
            }
        }
    }

    private SecureSocketOptions SecureSocketOption() => _smtp.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto;

    private static async Task<IMailFolder?> ResolveSentFolderAsync(ImapClient imap, string? configuredName)
    {
        if (!string.IsNullOrWhiteSpace(configuredName))
        {
            try { return await imap.GetFolderAsync(configuredName); }
            catch { /* fallback ai nomi standard sotto */ }
        }

        try
        {
            var special = imap.GetFolder(SpecialFolder.Sent);
            if (special is not null)
            {
                return special;
            }
        }
        catch { /* server senza estensione SPECIAL-USE: prova i nomi comuni */ }

        foreach (var name in new[] { "Sent", "Sent Items", "Posta inviata", "Posta Inviata", "INVIATA", "Inviata" })
        {
            try { return await imap.GetFolderAsync(name); }
            catch { /* nome non esistente su questo server, prova il successivo */ }
        }

        return null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_smtpClient is not null)
        {
            try { await _smtpClient.DisconnectAsync(true); } catch { /* già disconnesso */ }
            _smtpClient.Dispose();
        }

        if (_imapClient is not null)
        {
            try { await _imapClient.DisconnectAsync(true); } catch { /* già disconnesso */ }
            _imapClient.Dispose();
        }
    }
}
