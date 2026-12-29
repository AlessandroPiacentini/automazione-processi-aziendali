using MimeKit;

namespace GECO.CRM.Worker.Mailing;

public sealed record BounceParseResult(bool IsHardBounce, string? RecipientEmail, string? StatusCode, string? DiagnosticCode)
{
    public static readonly BounceParseResult NotABounce = new(false, null, null, null);
}

/// <summary>
/// Riconosce i DSN di bounce (RFC 3464, <c>multipart/report; report-type=delivery-status</c>) —
/// mai dal testo/oggetto del messaggio, solo dalla struttura MIME standard, per non confondere una
/// mail legittima che PARLA di un bounce con un bounce vero.
/// Solo i bounce "hard" (classe di stato 5.x, fallimento permanente) fanno scattare
/// <c>EmailStatus=Bounced</c> — un 4.x è un problema temporaneo (mailbox piena, greylisting) e non
/// deve marcare il contatto come indirizzo non valido.
/// </summary>
public static class BounceParser
{
    public static BounceParseResult Parse(MimeMessage message)
    {
        if (message.Body is not MultipartReport report ||
            !string.Equals(report.ReportType, "delivery-status", StringComparison.OrdinalIgnoreCase))
        {
            return BounceParseResult.NotABounce;
        }

        var statusPart = report.OfType<MessageDeliveryStatus>().FirstOrDefault();
        if (statusPart is null)
        {
            return BounceParseResult.NotABounce;
        }

        // Il primo gruppo è per-messaggio, quelli successivi per-destinatario (RFC 3464 §2.2).
        var recipientGroup = statusPart.StatusGroups.Skip(1).FirstOrDefault();
        if (recipientGroup is null)
        {
            return BounceParseResult.NotABounce;
        }

        var recipientEmail = ExtractEmail(recipientGroup["Final-Recipient"] ?? recipientGroup["Original-Recipient"]);
        var status = recipientGroup["Status"];
        var diagnosticCode = recipientGroup["Diagnostic-Code"];

        var isHardBounce = status is not null && status.TrimStart().StartsWith("5.", StringComparison.Ordinal);

        return new BounceParseResult(isHardBounce, recipientEmail, status, diagnosticCode);
    }

    private static string? ExtractEmail(string? addressField)
    {
        if (string.IsNullOrWhiteSpace(addressField))
        {
            return null;
        }

        // Formato "rfc822;email@dominio.it" (a volte con spazi o <>).
        var value = addressField;
        var semicolon = value.IndexOf(';');
        if (semicolon >= 0)
        {
            value = value[(semicolon + 1)..];
        }

        value = value.Trim().Trim('<', '>').Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
