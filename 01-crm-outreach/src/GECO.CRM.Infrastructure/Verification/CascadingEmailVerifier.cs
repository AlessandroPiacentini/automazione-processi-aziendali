using GECO.CRM.Domain.Verification;

namespace GECO.CRM.Infrastructure.Verification;

/// <summary>Prova ogni verificatore in ordine, si ferma al primo esito non-Unknown; se tutti sono Unknown restituisce l'ultimo.</summary>
public class CascadingEmailVerifier(IReadOnlyList<IEmailVerifier> verifiers) : IEmailVerifier
{
    public async Task<EmailVerificationResult> VerifyAsync(string email, CancellationToken cancellationToken = default)
    {
        if (verifiers.Count == 0)
        {
            throw new InvalidOperationException("Nessun verificatore configurato nella cascata.");
        }

        EmailVerificationResult? last = null;
        foreach (var verifier in verifiers)
        {
            last = await verifier.VerifyAsync(email, cancellationToken);
            if (last.Status is not EmailVerificationStatus.Unknown)
            {
                return last;
            }
        }

        return last!;
    }
}
