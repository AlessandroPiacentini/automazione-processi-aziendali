using Microsoft.IdentityModel.Protocols;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace GECO.CRM.IntegrationTests.Api;

/// <summary>
/// Come <see cref="CrmWebApplicationFactory"/> ma SENZA bypassare l'autenticazione: usa la
/// configurazione OIDC reale del Program (Cookie + OpenIdConnect), con metadata statici al posto
/// della discovery (.well-known/openid-configuration) verso auth.example.com — il client OIDC
/// reale non è ancora registrato lì, quindi la discovery fallirebbe in test. Serve a verificare che
/// una richiesta non autenticata venga correttamente reindirizzata al challenge OIDC.
/// </summary>
public class UnauthenticatedCrmWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public UnauthenticatedCrmWebApplicationFactory()
    {
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<CrmDbContext>>();
            services.AddDbContext<CrmDbContext>(options => options.UseSqlite(_connection));

            services.PostConfigure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, options =>
            {
                // Configurazione statica: il test non deve mai contattare un server di login vero.
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(new OpenIdConnectConfiguration
                {
                    AuthorizationEndpoint = "https://auth.example.com/connect/authorize",
                    TokenEndpoint = "https://auth.example.com/connect/token",
                    Issuer = "https://auth.example.com"
                });
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
        }
    }
}
