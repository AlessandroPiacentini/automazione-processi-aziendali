using GECO.Corso.Domain.Enums;

namespace GECO.Corso.Domain.Entities;

public enum StatoPagamento
{
    /// <summary>Checkout completato ma pagamento non ancora confermato (metodi a conferma differita).</summary>
    InAttesa = 1,
    Pagato = 2,
    Fallito = 3,
    Rimborsato = 4,
    Contestato = 5,
}

public enum TipoPagamento
{
    /// <summary>Acquisto di un piano del corso (crea l'accesso o alza il piano).</summary>
    Corso = 1,
    /// <summary>Ore di consulenza con Alessandro: non crea account e non cambia il piano.</summary>
    Consulenza = 2,
    /// <summary>Corso e ore di consulenza nello stesso pagamento: crea l'accesso come il corso e registra anche le ore.</summary>
    Misto = 3,
    /// <summary>Una rata di un piano pagato a rate mensili (abbonamento).</summary>
    Rate = 4,
    /// <summary>Saldo anticipato del residuo di un piano a rate (online o con bonifico).</summary>
    Saldo = 5,
}

/// <summary>Un pagamento Stripe Checkout. La fonte di verità è il webhook firmato.</summary>
public class Pagamento
{
    public Guid Id { get; private set; }
    public string StripeSessionId { get; private set; } = "";
    public string? StripePaymentIntentId { get; set; }
    public string Email { get; private set; } = "";
    public TipoPagamento Tipo { get; set; } = TipoPagamento.Corso;
    /// <summary>Il piano acquistato. Vuoto per le consulenze.</summary>
    public Piano? Piano { get; private set; }
    /// <summary>Ore di consulenza (anche mezze ore). Solo per le consulenze.</summary>
    public decimal? Ore { get; set; }
    /// <summary>Solo per i pagamenti a rate: quale rata è (1, 2, ...) e quante sono in tutto.</summary>
    public int? RataNumero { get; set; }
    public int? RateTotali { get; set; }
    /// <summary>Quanto ha davvero pagato il cliente (listino meno sconto).</summary>
    public long ImportoCentesimi { get; set; }
    /// <summary>Prezzo di listino prima dello sconto. 0 se non noto (pagamenti più vecchi).</summary>
    public long ImportoListinoCentesimi { get; set; }
    /// <summary>Sconto in valuta applicato nel link di pagamento.</summary>
    public long ScontoCentesimi { get; set; }
    /// <summary>Motivo dello sconto, scritto da chi ha creato il link (nota interna).</summary>
    public string? NotaSconto { get; set; }
    public string Valuta { get; set; } = "eur";
    /// <summary>Dati di fatturazione che il cliente scrive nel pagamento (Stripe). Vuoti se non li ha indicati.</summary>
    public string? Intestatario { get; set; }
    /// <summary>Partita IVA / VAT ID del cliente, se azienda, nella forma «tipo valore» (es. «eu_vat IT01234567890»).</summary>
    public string? PartitaIva { get; set; }
    /// <summary>Paese di fatturazione (codice a due lettere).</summary>
    public string? Paese { get; set; }
    /// <summary>card, klarna, ... (come lo riporta Stripe). Null finché non è noto.</summary>
    public string? Metodo { get; set; }
    public StatoPagamento Stato { get; set; }
    public Guid? StudenteId { get; set; }
    public long ImportoRimborsatoCentesimi { get; set; }
    public DateTime CreatoIl { get; private set; }
    public DateTime? PagatoIl { get; set; }
    public DateTime? RimborsatoIl { get; set; }

    /// <summary>Qualcosa da guardare in admin (rimborso, contestazione, piano non riconosciuto, ...).</summary>
    public bool DaRivedere { get; set; }
    public string? Nota { get; set; }

    /// <summary>Fattura emessa in GECO.Fatturazione per questo pagamento (id e numero «0031/2026»). Vuoti finché non è emessa.</summary>
    public Guid? FatturaId { get; set; }
    public string? FatturaNumero { get; set; }
    public DateTime? FatturaEmessaIl { get; set; }
    /// <summary>Id del cliente in Fatturazione, riusato per i pagamenti successivi della stessa email (così non nascono doppioni).</summary>
    public int? FatturaClienteId { get; set; }
    /// <summary>Ultimo errore di emissione (vuoto se va tutto bene) e numero di tentativi falliti.</summary>
    public string? FatturaErrore { get; set; }
    public int FatturaTentativi { get; set; }

    private Pagamento() { }

    public static Pagamento Create(string sessionId, string email, Piano? piano, StatoPagamento stato, DateTime adesso)
        => new()
        {
            Id = Guid.NewGuid(),
            StripeSessionId = sessionId,
            Email = email.Trim(),
            Piano = piano,
            Stato = stato,
            CreatoIl = adesso,
        };

    public void Segnala(string nota)
    {
        DaRivedere = true;
        Nota = string.IsNullOrEmpty(Nota) ? nota : (Nota.Contains(nota) ? Nota : $"{Nota} · {nota}");
        if (Nota!.Length > 500) Nota = Nota[..500];
    }
}

/// <summary>Eventi Stripe già elaborati: serve a non eseguire due volte lo stesso webhook.</summary>
public class StripeEvento
{
    public string Id { get; private set; } = "";
    public string Tipo { get; private set; } = "";
    public DateTime ElaboratoIl { get; private set; }

    private StripeEvento() { }

    public static StripeEvento Create(string id, string tipo, DateTime adesso)
        => new() { Id = id, Tipo = tipo, ElaboratoIl = adesso };
}
