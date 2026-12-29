namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>Configurazione di WhatsApp Business Cloud API. I segreti stanno in file fuori dal repository e leggibili solo dall'utente.</summary>
public sealed class WhatsAppSettings
{
    /// <summary>Attiva il canale.</summary>
    public bool Enabled { get; set; }

    /// <summary>Id del numero WhatsApp Business.</summary>
    public string? PhoneNumberId { get; set; }

    /// <summary>File con il token di accesso (una riga).</summary>
    public string? AccessTokenFile { get; set; }

    /// <summary>File con il segreto dell'app (firma dei webhook).</summary>
    public string? AppSecretFile { get; set; }

    /// <summary>File con il token di verifica dell'endpoint (scelto da noi, letto da Meta).</summary>
    public string? VerifyTokenFile { get; set; }

    /// <summary>L'agente che riceve i messaggi dei lead.</summary>
    public string TargetAgent { get; set; } = "sales.lead-setting";

    /// <summary>Il tenant dei lead.</summary>
    public string Tenant { get; set; } = "personale";

    /// <summary>Base dell'API.</summary>
    public string ApiBase { get; set; } = "https://graph.facebook.com/v21.0/";
}
