namespace GECO.Corso.Web.Billing.Fatturazione;

/// <summary>Collegamento a GECO.Fatturazione. Il segreto arriva solo da variabile d'ambiente (<c>Fatturazione__ClientSecret</c>).</summary>
public class FatturazioneOptions
{
    public const string Section = "Fatturazione";

    public bool Enabled { get; set; }
    public string BaseUrl { get; set; } = "https://gestionale.example.com";
    public string Authority { get; set; } = "https://auth.example.com";
    public string ClientId { get; set; } = "geco-corso-svc";
    public string ClientSecret { get; set; } = "";
    public string Scope { get; set; } = "geco.fatturazione.read geco.fatturazione.write";
    /// <summary>Conto corrente di GE.CO. Group SAGL su cui emettere (id in Fatturazione).</summary>
    public Guid ContoCorrenteId { get; set; }
    /// <summary>Si fatturano solo i pagamenti incassati da questo momento (UTC) in poi: i precedenti sono già stati fatturati a mano.</summary>
    public DateTime? EmettiDa { get; set; }
    public int IntervalloSecondi { get; set; } = 60;
    /// <summary>Dopo tanti tentativi falliti il pagamento si segnala in admin e non si riprova più da solo.</summary>
    public int TentativiMax { get; set; } = 12;

    public bool Configurato =>
        Enabled && EmettiDa is not null && ContoCorrenteId != Guid.Empty
        && !string.IsNullOrWhiteSpace(ClientSecret) && !string.IsNullOrWhiteSpace(BaseUrl);
}
