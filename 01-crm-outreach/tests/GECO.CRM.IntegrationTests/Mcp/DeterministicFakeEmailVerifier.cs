using GECO.CRM.Domain.Verification;

namespace GECO.CRM.IntegrationTests.Mcp;

/// <summary>
/// Sostituisce <c>IEmailVerifier</c> in <see cref="CrmMcpWebApplicationFactory"/>: nessun test MCP deve
/// mai dipendere da una vera risoluzione DNS/chiamata di rete (stessa cautela già applicata a
/// SyntaxAndMxVerifier — vedi la deviazione dichiarata su T13.2 punto 4). Esito deterministico dal
/// prefisso della parte locale: "bad." → Invalid, altrimenti Valid.
/// </summary>
public class DeterministicFakeEmailVerifier : IEmailVerifier
{
    public Task<EmailVerificationResult> VerifyAsync(string email, CancellationToken cancellationToken = default)
    {
        var localPart = email.Split('@')[0];
        var status = localPart.StartsWith("bad.", StringComparison.OrdinalIgnoreCase)
            ? EmailVerificationStatus.Invalid
            : EmailVerificationStatus.Valid;
        return Task.FromResult(new EmailVerificationResult(status, null, "fake-test", DateTime.UtcNow));
    }
}
