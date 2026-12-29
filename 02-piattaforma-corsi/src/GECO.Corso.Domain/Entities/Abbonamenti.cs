using GECO.Corso.Domain.Enums;

namespace GECO.Corso.Domain.Entities;

public enum StatoAbbonamento
{
    /// <summary>Le rate sono in corso: ogni mese Stripe addebita la rata.</summary>
    InCorso = 1,
    /// <summary>Tutte le rate sono state pagate: l'abbonamento è finito e l'accesso resta.</summary>
    Completato = 2,
    /// <summary>Interrotto prima della fine (rata non pagata o abbonamento annullato): l'accesso è stato sospeso.</summary>
    Interrotto = 3,
    /// <summary>Sostituito da un passaggio di piano: le rate già pagate sono state scalate dal prezzo del piano nuovo.</summary>
    Sostituito = 4,
}

/// <summary>
/// Un piano del corso pagato a rate mensili con un abbonamento Stripe. L'abbonamento si ferma da solo dopo l'ultima rata.
/// Ogni rata incassata è anche un <see cref="Pagamento"/> (per l'elenco e il CSV).
/// </summary>
public class Abbonamento
{
    public Guid Id { get; private set; }
    public string StripeSubscriptionId { get; private set; } = "";
    public string? StripeCustomerId { get; set; }
    public string Email { get; private set; } = "";
    public Guid? StudenteId { get; set; }
    public Piano Piano { get; private set; }
    public int RateTotali { get; private set; }
    public long RataCentesimi { get; private set; }
    /// <summary>Importo pagato subito, in più alle rate (0 se non c'è anticipo).</summary>
    public long AnticipoCentesimi { get; private set; }
    /// <summary>Le lezioni si aprono man mano che le rate sono pagate (altrimenti l'accesso è completo da subito).</summary>
    public bool SbloccoProgressivo { get; private set; }
    public string Valuta { get; set; } = "eur";
    public int RatePagate { get; set; }
    public StatoAbbonamento Stato { get; set; } = StatoAbbonamento.InCorso;
    public DateTime CreatoIl { get; private set; }
    public DateTime? UltimoPagamentoIl { get; set; }
    /// <summary>Qualcosa da guardare in admin (rata non pagata, interruzione).</summary>
    public bool DaRivedere { get; set; }
    /// <summary>L'accesso è stato sospeso perché una rata non è stata pagata: si riattiva da solo quando la rata viene incassata.</summary>
    public bool SospesoPerRata { get; set; }
    public string? Nota { get; set; }

    private Abbonamento() { }

    /// <summary>Si crea al pagamento della prima rata: quindi parte già con una rata pagata.</summary>
    public static Abbonamento Create(string subscriptionId, string? customerId, string email, Piano piano, int rateTotali, long rataCentesimi,
        string valuta, DateTime adesso, Guid? studenteId, long anticipoCentesimi = 0, bool sbloccoProgressivo = false)
        => new()
        {
            Id = Guid.NewGuid(),
            StripeSubscriptionId = subscriptionId,
            StripeCustomerId = customerId,
            Email = email.Trim(),
            StudenteId = studenteId,
            Piano = piano,
            RateTotali = rateTotali,
            RataCentesimi = rataCentesimi,
            AnticipoCentesimi = anticipoCentesimi,
            SbloccoProgressivo = sbloccoProgressivo,
            Valuta = string.IsNullOrEmpty(valuta) ? "eur" : valuta,
            RatePagate = 1,
            CreatoIl = adesso,
            UltimoPagamentoIl = adesso,
        };
}
