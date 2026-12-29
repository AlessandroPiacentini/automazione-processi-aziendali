using System.Net.Http.Headers;
using System.Net.Http.Json;
using GECO.CRM.Domain.Verification;
using Microsoft.Extensions.Configuration;

namespace GECO.CRM.Infrastructure.Verification;

/// <summary>
/// Secondo anello della cascata, opzionale: nessun provider reale è ancora stato scelto da
/// Alessandro, quindi questo è un adattatore **generico** (chiave Bearer + risposta JSON
/// <c>{"status": "...", "detail": "..."}</c>, una forma comune a molti provider di verifica email) —
/// da adattare alla risposta esatta del provider reale una volta scelto, dichiarato esplicitamente
/// invece di finger di integrare un servizio specifico mai deciso. Si auto-esclude dalla cascata
/// (vedi <see cref="IsConfigured"/>, usato dalla composizione DI) quando <c>CRM_EMAIL_VERIFY_API_KEY</c>
/// non è valorizzata — non deve mai essere l'unica cosa che rompe l'avvio del sistema.
/// </summary>
public class ExternalApiEmailVerifier(HttpClient httpClient, IConfiguration configuration) : IEmailVerifier
{
    private const string ProviderName = "external-api";

    public static bool IsConfigured(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration["CRM_EMAIL_VERIFY_API_KEY"]);

    public async Task<EmailVerificationResult> VerifyAsync(string email, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var apiKey = configuration["CRM_EMAIL_VERIFY_API_KEY"];
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            // Non dovrebbe mai essere invocato se non configurato (la composizione DI lo esclude a
            // monte, vedi ServiceCollectionExtensions.AddEmailVerification) — rete di sicurezza.
            return new EmailVerificationResult(EmailVerificationStatus.Unknown, "Provider esterno non configurato.", ProviderName, now);
        }

        var baseUrl = configuration["Outreach:EmailVerification:ApiBaseUrl"] ?? "https://api.example-email-verify.invalid/v1/verify";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}?email={Uri.EscapeDataString(email)}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            using var response = await httpClient.SendAsync(request, cancellationToken);
            if ((int)response.StatusCode == 429)
            {
                return new EmailVerificationResult(EmailVerificationStatus.RateLimited, "Provider esterno: rate limit (HTTP 429).", ProviderName, now);
            }
            if (!response.IsSuccessStatusCode)
            {
                return new EmailVerificationResult(EmailVerificationStatus.Unknown, $"Provider esterno: HTTP {(int)response.StatusCode}.", ProviderName, now);
            }

            var payload = await response.Content.ReadFromJsonAsync<ExternalApiResponse>(cancellationToken);
            return new EmailVerificationResult(MapProviderStatus(payload?.Status), payload?.Detail, ProviderName, now);
        }
        catch (Exception ex)
        {
            return new EmailVerificationResult(EmailVerificationStatus.Unknown, $"Provider esterno non raggiungibile: {ex.Message}", ProviderName, now);
        }
    }

    private static EmailVerificationStatus MapProviderStatus(string? providerStatus) => providerStatus?.Trim().ToLowerInvariant() switch
    {
        "valid" or "deliverable" => EmailVerificationStatus.Valid,
        "invalid" or "undeliverable" => EmailVerificationStatus.Invalid,
        "catch-all" or "catch_all" or "accept-all" => EmailVerificationStatus.CatchAll,
        _ => EmailVerificationStatus.Unknown
    };

    private sealed record ExternalApiResponse(string? Status, string? Detail);
}
