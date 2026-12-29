using SmtpServer;
using SmtpServer.Authentication;

namespace GECO.CRM.IntegrationTests.Mailing;

/// <summary>Il server SMTP fittizio deve accettare AUTH per esercitare lo stesso codice usato con del provider.</summary>
public class AcceptAllAuthenticator : IUserAuthenticator
{
    public Task<bool> AuthenticateAsync(ISessionContext context, string user, string password, CancellationToken cancellationToken) =>
        Task.FromResult(true);
}
