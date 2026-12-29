using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using GECO.CRM.Domain.Verification;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GECO.CRM.IntegrationTests.Mcp;

/// <summary>DB SQLite in-memory dedicato + CRM_MCP_TOKEN noto, per esercitare l'endpoint /mcp con un vero McpClient.</summary>
public class CrmMcpWebApplicationFactory(string mcpToken) : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection = CreateOpenConnection();

    private static SqliteConnection CreateOpenConnection()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        return connection;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection([new KeyValuePair<string, string?>("CRM_MCP_TOKEN", mcpToken)]);
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<CrmDbContext>>();
            services.AddDbContext<CrmDbContext>(options => options.UseSqlite(_connection));

            // Configurazione statica: i test non devono mai contattare un server di login vero.
            services.PostConfigure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, options =>
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(new OpenIdConnectConfiguration
                {
                    AuthorizationEndpoint = "https://auth.example.com/connect/authorize",
                    TokenEndpoint = "https://auth.example.com/connect/token",
                    Issuer = "https://auth.example.com"
                }));

            // T13.2/T13.3 — nessun test MCP deve dipendere da rete reale (DNS/HTTP): sostituisce la
            // cascata reale con un finto deterministico, ovunque IEmailVerifier venga risolto.
            services.RemoveAll<IEmailVerifier>();
            services.AddScoped<IEmailVerifier, DeterministicFakeEmailVerifier>();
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
