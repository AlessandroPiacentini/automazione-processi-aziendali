namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>I segreti di WhatsApp letti dai loro file; null se manca qualcosa (il canale resta spento, fail closed).</summary>
public sealed record WhatsAppSecrets(string AccessToken, string AppSecret, string VerifyToken)
{
    /// <summary>Legge i tre file. Restituisce null se la configurazione è incompleta o un file non si legge.</summary>
    public static WhatsAppSecrets? Read(WhatsAppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.PhoneNumberId))
            return null;
        try
        {
            var token = Line(settings.AccessTokenFile);
            var secret = Line(settings.AppSecretFile);
            var verify = Line(settings.VerifyTokenFile);
            return token is null || secret is null || verify is null ? null : new WhatsAppSecrets(token, secret, verify);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? Line(string? file) => !string.IsNullOrWhiteSpace(file) && File.Exists(file) && File.ReadAllText(file).Trim() is { Length: > 0 } text ? text : null;
}
