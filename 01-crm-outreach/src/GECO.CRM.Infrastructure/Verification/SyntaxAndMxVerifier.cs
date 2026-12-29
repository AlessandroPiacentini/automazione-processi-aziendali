using System.Net.Mail;
using DnsClient;
using GECO.CRM.Domain.Verification;

namespace GECO.CRM.Infrastructure.Verification;

/// <summary>
/// Primo anello della cascata, gratis e sempre presente: sintassi RFC (via <see cref="MailAddress"/>,
/// pragmatico invece di reinventare una regex RFC 5322 completa) + risoluzione MX del dominio (via
/// <c>DnsClient</c> — il BCL .NET non espone query DNS grezze per record MX, solo risoluzione A/AAAA).
/// Non può mai confermare che una casella *specifica* esista (serve SMTP handshake o un provider esterno):
/// un dominio con MX valido resta <see cref="EmailVerificationStatus.Unknown"/>, mai <c>Valid</c>.
/// </summary>
public class SyntaxAndMxVerifier : IEmailVerifier
{
    private const string ProviderName = "syntax-mx";
    private static readonly LookupClient DnsLookup = new();

    public async Task<EmailVerificationResult> VerifyAsync(string email, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        if (!MailAddress.TryCreate(email, out var parsed) || !email.Contains('@'))
        {
            return new EmailVerificationResult(EmailVerificationStatus.Invalid, "Sintassi non valida.", ProviderName, now);
        }

        var domain = parsed.Host;
        try
        {
            var mxResult = await DnsLookup.QueryAsync(domain, QueryType.MX, cancellationToken: cancellationToken);
            if (mxResult.Answers.MxRecords().Any())
            {
                return new EmailVerificationResult(
                    EmailVerificationStatus.Unknown,
                    "Sintassi valida, dominio con record MX — la casella specifica non è confermabile senza un provider esterno.",
                    ProviderName, now);
            }

            return new EmailVerificationResult(EmailVerificationStatus.Invalid, $"Dominio '{domain}' senza record MX.", ProviderName, now);
        }
        catch (Exception ex)
        {
            // Un errore di risoluzione DNS (timeout, rete irraggiungibile) non è una prova che l'indirizzo
            // sia invalido — non bloccare un contatto per un problema di rete transitorio.
            return new EmailVerificationResult(EmailVerificationStatus.Unknown, $"Verifica MX non riuscita: {ex.Message}", ProviderName, now);
        }
    }
}
