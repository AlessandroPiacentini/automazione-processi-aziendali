using System.Text.RegularExpressions;
using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Infrastructure.Mailing;

/// <summary>
/// Rendering di un EmailTemplate per un Contact specifico: sostituzione segnaposto + testo semplice
/// per il MIME multipart. Il footer con mittente identificabile + link di disiscrizione
/// è **sempre appeso automaticamente**, non un segnaposto opzionale che
/// l'autore del template potrebbe dimenticare di includere.
/// </summary>
public static partial class TemplateRenderer
{
    public sealed record RenderedEmail(string Subject, string HtmlBody, string PlainTextBody);

    /// <param name="unsubscribeUrl">URL completo verso l'endpoint pubblico che imposta Contact.Unsubscribed (es. https://crm.example.com/unsubscribe/{id}).</param>
    public static RenderedEmail Render(EmailTemplate template, Contact contact, string unsubscribeUrl)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(contact);
        ArgumentException.ThrowIfNullOrWhiteSpace(unsubscribeUrl);

        var saluto = string.IsNullOrWhiteSpace(contact.FullName) ? "Buongiorno," : $"Buongiorno {FirstName(contact.FullName)},";

        string Substitute(string text) => text
            .Replace("{{Saluto}}", saluto)
            .Replace("{{FullName}}", contact.FullName)
            .Replace("{{Company}}", contact.Company ?? string.Empty)
            .Replace("{{Role}}", contact.Role ?? string.Empty);

        var subject = Substitute(template.Subject);
        var htmlBody = Substitute(template.HtmlBody) + BuildFooter(unsubscribeUrl);
        var plainTextBody = HtmlToPlainText(htmlBody);

        return new RenderedEmail(subject, htmlBody, plainTextBody);
    }

    /// <summary>Primo token di FullName ("Buongiorno Gianluca," non "Buongiorno Gianluca Neri,").</summary>
    private static string FirstName(string fullName) =>
        fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];

    // HtmlToPlainText scarta gli attributi (href compreso) di ogni tag: l'URL va quindi ripetuto
    // anche come testo visibile, altrimenti la versione plain-text dell'email (parte del multipart
    // MIME, letta da molti client) perde il link di disiscrizione pur mostrando "annulla l'iscrizione".
    private static string BuildFooter(string unsubscribeUrl) =>
        $"""
         <hr style="margin-top:24px;border:none;border-top:1px solid #ddd;" />
         <p style="font-size:12px;color:#666;">
         GE.CO. Group Sagl &mdash; Chiasso, Svizzera &mdash; outreach@example.com<br/>
         Se non vuoi ricevere altre comunicazioni da parte nostra, <a href="{unsubscribeUrl}">annulla l'iscrizione</a> ({unsubscribeUrl}).
         </p>
         """;

    /// <summary>Conversione HTML→testo semplice minimale, portata identica dal mail-sender legacy.</summary>
    public static string HtmlToPlainText(string html)
    {
        var text = html;
        text = BrTagRegex().Replace(text, "\n");
        text = ClosingPRegex().Replace(text, "\n\n");
        text = StrongTagRegex().Replace(text, "");
        text = AnyTagRegex().Replace(text, "");
        text = text
            .Replace("&mdash;", "—")
            .Replace("&egrave;", "è")
            .Replace("&eacute;", "é")
            .Replace("&ograve;", "ò")
            .Replace("&middot;", "·")
            .Replace("&amp;", "&")
            .Replace("&quot;", "\"")
            .Replace("&nbsp;", " ");
        text = ExtraBlankLinesRegex().Replace(text, "\n\n");
        return text.Trim();
    }

    [GeneratedRegex("<br\\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BrTagRegex();

    [GeneratedRegex("</p>", RegexOptions.IgnoreCase)]
    private static partial Regex ClosingPRegex();

    [GeneratedRegex("</?strong>", RegexOptions.IgnoreCase)]
    private static partial Regex StrongTagRegex();

    [GeneratedRegex("<[^>]+>", RegexOptions.Singleline)]
    private static partial Regex AnyTagRegex();

    [GeneratedRegex("\n{3,}")]
    private static partial Regex ExtraBlankLinesRegex();
}
