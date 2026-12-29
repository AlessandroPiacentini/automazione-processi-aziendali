using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.Web.Billing;

/// <summary>Cosa si sa di un pagamento non riuscito, comunque arrivi (webhook o importazione dello storico).</summary>
public record DatiTentativo(
    string Riferimento, TipoTentativo Tipo, DateTime AvvenutoIl,
    string? StripeSessionId = null, string? StripePaymentIntentId = null, string? Email = null, Piano? Piano = null,
    long ImportoCentesimi = 0, string? Valuta = null, string? Metodo = null,
    string? Codice = null, string? Motivo = null);

/// <summary>
/// Registro dei pagamenti non andati a buon fine. Non salva da solo: lo fa il chiamante, nella sua transazione.
/// Lo stesso evento non si registra due volte (indice unico sul riferimento Stripe).
/// </summary>
public class TentativiRegistro(CorsoDbContext db)
{
    /// <summary>True se è un tentativo nuovo, false se c'era già.</summary>
    public async Task<bool> RegistraAsync(DatiTentativo d, CancellationToken ct = default)
    {
        if (db.TentativiPagamento.Local.Any(t => t.Riferimento == d.Riferimento)
            || await db.TentativiPagamento.AnyAsync(t => t.Riferimento == d.Riferimento, ct)) return false;

        var t = TentativoPagamento.Create(d.Riferimento, d.Tipo, d.AvvenutoIl);
        t.StripeSessionId = d.StripeSessionId;
        t.StripePaymentIntentId = d.StripePaymentIntentId;
        t.Email = string.IsNullOrWhiteSpace(d.Email) ? null : Taglia(d.Email.Trim(), 256);
        t.Piano = d.Piano;
        t.ImportoCentesimi = d.ImportoCentesimi;
        t.Valuta = string.IsNullOrEmpty(d.Valuta) ? "eur" : d.Valuta!;
        t.Metodo = Taglia(d.Metodo, 40);
        t.Codice = Taglia(d.Codice, 80);
        t.Motivo = Taglia(d.Motivo, 300);

        // Se il cliente ha già pagato quel piano dopo questo tentativo, non c'è niente da recuperare.
        if (t.Email?.ToLowerInvariant() is { } email && t.Piano is { } piano
            && await db.Pagamenti.AnyAsync(p => p.Stato == StatoPagamento.Pagato && p.Email.ToLower() == email && p.Piano == piano
                                                && p.PagatoIl >= d.AvvenutoIl, ct))
            t.RisoltoIl = d.AvvenutoIl;

        db.TentativiPagamento.Add(t);
        return true;
    }

    /// <summary>Un pagamento è andato a buon fine: i tentativi falliti della stessa sessione, dello stesso pagamento o dello stesso cliente e piano non servono più.</summary>
    public async Task RisolviAsync(string? sessionId, string? paymentIntentId, string? email, Piano? piano, DateTime adesso, CancellationToken ct = default)
    {
        var mail = string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();
        var aperti = await db.TentativiPagamento
            .Where(t => t.RisoltoIl == null
                        && ((sessionId != null && t.StripeSessionId == sessionId)
                            || (paymentIntentId != null && t.StripePaymentIntentId == paymentIntentId)
                            || (mail != null && piano != null && t.Email != null && t.Email.ToLower() == mail && t.Piano == piano)))
            .ToListAsync(ct);
        foreach (var t in aperti) t.RisoltoIl = adesso;
    }

    private static string? Taglia(string? v, int max) => v is null ? null : (v.Length > max ? v[..max] : v);
}
