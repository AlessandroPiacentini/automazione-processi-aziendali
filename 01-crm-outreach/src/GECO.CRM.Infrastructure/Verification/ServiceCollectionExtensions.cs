using GECO.CRM.Domain.Repositories;
using GECO.CRM.Domain.Verification;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GECO.CRM.Infrastructure.Verification;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// La cascata è composta a ogni scope, non catturata una volta sola all'avvio — stessa
    /// filosofia di <c>GuardrailService</c> che rilegge <c>IConfiguration</c> a ogni chiamata invece di
    /// congelarla: <c>CRM_EMAIL_VERIFY_API_KEY</c> aggiunta/rimossa a runtime (env var di un container
    /// riavviato) si riflette senza dover ricompilare la lista dei verificatori altrove.
    /// </summary>
    public static IServiceCollection AddEmailVerification(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<EmailVerificationOptions>(configuration.GetSection("Outreach:EmailVerification"));
        services.AddScoped<IEmailVerificationCacheRepository, EmailVerificationCacheRepository>();
        services.AddScoped<SyntaxAndMxVerifier>();
        services.AddHttpClient<ExternalApiEmailVerifier>();

        services.AddScoped<IEmailVerifier>(sp =>
        {
            var config = sp.GetRequiredService<IConfiguration>();
            var chain = new List<IEmailVerifier> { sp.GetRequiredService<SyntaxAndMxVerifier>() };
            if (ExternalApiEmailVerifier.IsConfigured(config))
            {
                chain.Add(sp.GetRequiredService<ExternalApiEmailVerifier>());
            }

            var cascade = new CascadingEmailVerifier(chain);
            return new CachingEmailVerifier(
                cascade,
                sp.GetRequiredService<IEmailVerificationCacheRepository>(),
                sp.GetRequiredService<IOptions<EmailVerificationOptions>>(),
                sp.GetRequiredService<IUnitOfWork>());
        });

        return services;
    }
}
