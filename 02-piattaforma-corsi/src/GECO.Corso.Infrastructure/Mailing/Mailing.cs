using System.Net;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace GECO.Corso.Infrastructure.Mailing;

public record MailMessageData(string To, string Subject, string Html, string Text);

public interface IMailSender
{
    /// <summary>Invia subito; solleva eccezione se l'SMTP fallisce, così l'admin vede l'errore.</summary>
    Task SendAsync(MailMessageData message, CancellationToken ct = default);
    bool Configured { get; }
}

/// <summary>Usato quando l'SMTP non è configurato. Non scrive mai il contenuto (né i link) nei log.</summary>
public class LogOnlyMailSender(ILogger<LogOnlyMailSender> log) : IMailSender
{
    public bool Configured => false;

    public Task SendAsync(MailMessageData message, CancellationToken ct = default)
    {
        log.LogWarning("Email non inviata: SMTP non configurato (oggetto: {Subject})", message.Subject);
        return Task.CompletedTask;
    }
}

public class SmtpMailSender(IOptions<SmtpOptions> options) : IMailSender
{
    private readonly SmtpOptions _o = options.Value;
    public bool Configured => _o.Configured;

    public async Task SendAsync(MailMessageData message, CancellationToken ct = default)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(_o.FromName, _o.FromAddress));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder { HtmlBody = message.Html, TextBody = message.Text }.ToMessageBody();

        using var client = new SmtpClient();
        await client.ConnectAsync(_o.Host, _o.Port, _o.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, ct);
        if (!string.IsNullOrEmpty(_o.User))
            await client.AuthenticateAsync(_o.User, _o.Password, ct);
        await client.SendAsync(mime, ct);
        await client.DisconnectAsync(true, ct);
    }
}

/// <summary>Testi brevi, in italiano. Ogni link compare anche come testo visibile.</summary>
public static class EmailTemplates
{
    public const string Firma = "GE.CO. Group Sagl";

    public static MailMessageData Invito(string to, string nome, string link)
        => Build(to, "Il tuo accesso al corso Italian AI Specialist", nome,
            "Il tuo accesso al corso è pronto. Scegli la tua password per entrare. Il link vale 7 giorni e si può usare una sola volta.",
            "Scegli la password", link);

    public static MailMessageData Benvenuto(string to, string nome, string link)
        => Build(to, "Benvenuto nel corso Italian AI Specialist", nome,
            "La password è impostata e l'accesso è attivo. Trovi le tue lezioni, con appunti e allegati.",
            "Vai al corso", link);

    public static MailMessageData PianoAggiornato(string to, string nome, string piano, string link)
        => Build(to, "Il tuo piano è stato aggiornato", nome,
            $"Il pagamento è arrivato: il tuo piano ora è {piano}. Le nuove lezioni sono già disponibili nel corso.",
            "Vai al corso", link);

    public static MailMessageData ResetPassword(string to, string nome, string link)
        => Build(to, "Reimposta la password del corso", nome,
            "Hai chiesto di reimpostare la password. Il link vale 2 ore e si può usare una sola volta. Se non sei stato tu, ignora questa email.",
            "Reimposta la password", link);

    /// <summary>Conferma di pagamento e ordine al cliente. Dice chiaramente che non è una fattura.</summary>
    public static MailMessageData ConfermaOrdine(string to, string nome, string descrizione, IEnumerable<string> righe, string chiusura)
    {
        var elenco = righe.ToList();
        var oggetto = $"Conferma del tuo ordine: {descrizione}";
        var li = string.Concat(elenco.Select(r => $"<li>{WebUtility.HtmlEncode(r)}</li>"));
        var html = $"""
            <div style="font-family:Arial,sans-serif;max-width:560px;margin:auto;color:#1b2430">
              <p>Ciao {WebUtility.HtmlEncode(nome)},</p>
              <p>Grazie! Il pagamento è arrivato. Ecco il riepilogo del tuo ordine:</p>
              <ul style="line-height:1.7">{li}</ul>
              <p>{WebUtility.HtmlEncode(chiusura)}</p>
              <p style="font-size:13px;color:#566">Questa email conferma il pagamento: non è una fattura.</p>
              <p style="font-size:12px;color:#889">{Firma}</p>
            </div>
            """;
        var text = $"Ciao {nome},\n\nGrazie! Il pagamento è arrivato. Ecco il riepilogo del tuo ordine:\n\n{string.Join("\n", elenco.Select(r => "- " + r))}\n\n{chiusura}\n\nQuesta email conferma il pagamento: non è una fattura.\n\n{Firma}\n";
        return new MailMessageData(to, oggetto, html, text);
    }

    /// <summary>Rata non pagata: l'accesso è stato sospeso. Testo breve, con la strada per risolvere.</summary>
    public static MailMessageData RateInterrotte(string to, string nome)
    {
        const string oggetto = "Pagamento a rate interrotto: accesso sospeso";
        var corpo = "Non siamo riusciti a incassare una rata del tuo piano, quindi l'accesso al corso è stato sospeso. Scrivici a info@example.com e lo sistemiamo insieme: appena il pagamento è regolare ti riattiviamo l'accesso.";
        var html = $"""<div style="font-family:Arial,sans-serif;max-width:560px;margin:auto;color:#1b2430"><p>Ciao {WebUtility.HtmlEncode(nome)},</p><p>{WebUtility.HtmlEncode(corpo)}</p><p style="font-size:12px;color:#889">{Firma}</p></div>""";
        return new MailMessageData(to, oggetto, html, $"Ciao {nome},\n\n{corpo}\n\n{Firma}\n");
    }

    private static MailMessageData Breve(string to, string oggetto, string nome, string corpo)
    {
        var html = $"""<div style="font-family:Arial,sans-serif;max-width:560px;margin:auto;color:#1b2430"><p>Ciao {WebUtility.HtmlEncode(nome)},</p><p>{WebUtility.HtmlEncode(corpo)}</p><p style="font-size:12px;color:#889">{Firma}</p></div>""";
        return new MailMessageData(to, oggetto, html, $"Ciao {nome},\n\n{corpo}\n\n{Firma}\n");
    }

    /// <summary>Una rata non è passata: l'accesso è sospeso fino al pagamento.</summary>
    public static MailMessageData RataNonPagata(string to, string nome)
        => Breve(to, "Rata non pagata: accesso sospeso",  nome,
            "Non siamo riusciti a incassare la rata del tuo piano, quindi l'accesso al corso è sospeso. Si riattiva da solo appena la rata viene pagata: Stripe riprova ad addebitarla nei prossimi giorni, oppure scrivici a info@example.com e troviamo insieme come sistemare.");

    /// <summary>La rata è stata incassata: l'accesso è tornato attivo.</summary>
    public static MailMessageData AccessoRiattivato(string to, string nome)
        => Breve(to, "Accesso riattivato", nome, "Abbiamo incassato la rata e il tuo accesso al corso è di nuovo attivo. Puoi riprendere da dove eri rimasto.");

    /// <summary>Avviso interno: è arrivato (o va rivisto) un ordine.</summary>
    public static MailMessageData AvvisoNuovoOrdine(string to, string oggetto, IEnumerable<string> righe)
    {
        var elenco = righe.ToList();
        var li = string.Concat(elenco.Select(r => $"<li>{WebUtility.HtmlEncode(r)}</li>"));
        var html = $"""<div style="font-family:Arial,sans-serif;max-width:560px;margin:auto;color:#1b2430"><p>{WebUtility.HtmlEncode(oggetto)}</p><ul style="line-height:1.7">{li}</ul><p style="font-size:12px;color:#889">{Firma}</p></div>""";
        var text = $"{oggetto}\n\n{string.Join("\n", elenco.Select(r => "- " + r))}\n\n{Firma}\n";
        return new MailMessageData(to, oggetto, html, text);
    }

    private static MailMessageData Build(string to, string oggetto, string nome, string corpo, string azione, string link)
    {
        var n = WebUtility.HtmlEncode(nome);
        var l = WebUtility.HtmlEncode(link);
        var html = $"""
            <div style="font-family:Arial,sans-serif;max-width:560px;margin:auto;color:#1b2430">
              <p>Ciao {n},</p>
              <p>{WebUtility.HtmlEncode(corpo)}</p>
              <p><a href="{l}" style="background:#1E4E8C;color:#fff;padding:10px 18px;border-radius:6px;text-decoration:none;display:inline-block">{WebUtility.HtmlEncode(azione)}</a></p>
              <p style="font-size:13px;color:#566">Se il pulsante non funziona, copia questo indirizzo nel browser:<br>{l}</p>
              <p style="font-size:12px;color:#889">{Firma}</p>
            </div>
            """;
        var text = $"Ciao {nome},\n\n{corpo}\n\n{azione}: {link}\n\n{Firma}\n";
        return new MailMessageData(to, oggetto, html, text);
    }
}
