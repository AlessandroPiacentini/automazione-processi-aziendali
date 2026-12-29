using GECO.Corso.Domain.Enums;

namespace GECO.Corso.Domain.Entities;

public enum TipoTentativo
{
    /// <summary>Il cliente ha aperto il pagamento e non l'ha completato: la sessione Stripe è scaduta.</summary>
    Abbandonato = 1,
    /// <summary>Il pagamento è stato tentato e la banca o il metodo lo hanno rifiutato.</summary>
    Rifiutato = 2,
    /// <summary>Una rata mensile non è stata incassata.</summary>
    RataRifiutata = 3,
}

/// <summary>
/// Un pagamento che non è andato a buon fine: sessione abbandonata, carta rifiutata, rata non incassata.
/// Serve solo a guardarli in admin: non cambia mai l'accesso di nessuno (per quello c'è già la sospensione per rata).
/// </summary>
public class TentativoPagamento
{
    public Guid Id { get; private set; }
    /// <summary>Identificativo Stripe unico: sessione (abbandono), addebito o pagamento (rifiuto), fattura+tentativo (rata). Evita i doppioni.</summary>
    public string Riferimento { get; private set; } = "";
    public TipoTentativo Tipo { get; private set; }
    public string? StripeSessionId { get; set; }
    public string? StripePaymentIntentId { get; set; }
    public string? Email { get; set; }
    public Piano? Piano { get; set; }
    public long ImportoCentesimi { get; set; }
    public string Valuta { get; set; } = "eur";
    public string? Metodo { get; set; }
    /// <summary>Codice di Stripe (es. insufficient_funds, card_declined, authentication_required).</summary>
    public string? Codice { get; set; }
    /// <summary>Motivo scritto in italiano per l'admin.</summary>
    public string? Motivo { get; set; }
    /// <summary>Quando è successo (data dell'evento su Stripe).</summary>
    public DateTime AvvenutoIl { get; private set; }
    /// <summary>Il cliente ha poi pagato lo stesso piano con la stessa email: non serve più ricontattarlo.</summary>
    public DateTime? RisoltoIl { get; set; }
    /// <summary>L'admin lo ha già visto o ricontattato.</summary>
    public bool Gestito { get; set; }

    private TentativoPagamento() { }

    public static TentativoPagamento Create(string riferimento, TipoTentativo tipo, DateTime avvenutoIl)
        => new() { Id = Guid.NewGuid(), Riferimento = riferimento, Tipo = tipo, AvvenutoIl = avvenutoIl };

    /// <summary>I codici più comuni di Stripe, in parole per chi guarda il pannello.</summary>
    public static string MotivoDa(string? codice, string? declino, string? messaggio)
    {
        var c = !string.IsNullOrEmpty(declino) ? declino : codice;
        return c switch
        {
            "insufficient_funds" => "Fondi insufficienti",
            "card_declined" or "generic_decline" => "Carta rifiutata dalla banca",
            "do_not_honor" => "Rifiutata dalla banca (senza motivo)",
            "expired_card" => "Carta scaduta",
            "incorrect_cvc" or "invalid_cvc" => "CVC errato",
            "incorrect_number" or "invalid_number" => "Numero carta errato",
            "lost_card" or "stolen_card" => "Carta bloccata (smarrita o rubata)",
            "fraudulent" => "Bloccata come sospetta frode",
            "authentication_required" or "payment_intent_authentication_failure" => "Autenticazione 3D Secure non completata",
            "processing_error" => "Errore di elaborazione",
            "withdrawn_approval" => "Approvazione ritirata dalla banca",
            _ => string.IsNullOrWhiteSpace(messaggio) ? (string.IsNullOrEmpty(c) ? "Motivo non indicato" : c) : messaggio!,
        };
    }
}
