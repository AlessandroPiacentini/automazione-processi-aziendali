using GECO.Corso.Domain.Enums;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace GECO.Corso.Web.Billing;

public record EsitoStorico(int Abbandoni, int Rifiuti, int GiaPresenti, int AltreApp);

/// <summary>
/// Importa da Stripe i pagamenti non riusciti già avvenuti (il webhook registra solo quelli da ora in poi):
/// sessioni scadute e addebiti rifiutati, solo quelli del corso (metadata app=corso). Si può ripetere senza doppioni.
/// </summary>
public class StripeStorico(IOptions<StripeOptions> opts, IStripeClientFactory clients, TentativiRegistro registro, CorsoDbContext db, TimeProvider time)
{
    public async Task<EsitoStorico> ImportaAsync(int giorni, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(opts.Value.SecretKey)) throw new InvalidOperationException("Chiave Stripe mancante.");
        var client = clients.Create(opts.Value.SecretKey);
        var da = time.GetUtcNow().UtcDateTime.AddDays(-Math.Clamp(giorni, 1, 3650));
        int abb = 0, rif = 0, gia = 0, altre = 0;

        var sessioni = new SessionService(client);
        await foreach (var s in sessioni.ListAutoPagingAsync(new SessionListOptions { Status = "expired", Created = new DateRangeOptions { GreaterThanOrEqual = da }, Limit = 100 }, cancellationToken: ct))
        {
            if (!s.Metadata.TryGetValue("app", out var app) || app != StripeWebhookHandler.App) { altre++; continue; }
            Piano? piano = s.Metadata.TryGetValue("piano", out var pr) && Enum.TryParse<Piano>(pr, true, out var pp) && Enum.IsDefined(pp) ? pp : null;
            var email = s.CustomerDetails?.Email ?? s.CustomerEmail;
            if (await registro.RegistraAsync(new DatiTentativo(s.Id, TipoTentativo.Abbandonato, s.Created, StripeSessionId: s.Id,
                    StripePaymentIntentId: s.PaymentIntentId, Email: email, Piano: piano, ImportoCentesimi: s.AmountTotal ?? 0, Valuta: s.Currency,
                    Motivo: "Ha aperto il pagamento e non l'ha completato"), ct)) abb++; else gia++;
        }

        var addebiti = new ChargeService(client);
        await foreach (var c in addebiti.ListAutoPagingAsync(new ChargeListOptions { Created = new DateRangeOptions { GreaterThanOrEqual = da }, Limit = 100 }, cancellationToken: ct))
        {
            if (c.Status != "failed") continue;
            if (c.Metadata is null || !c.Metadata.TryGetValue("app", out var app) || app != StripeWebhookHandler.App) { altre++; continue; }
            Piano? piano = c.Metadata.TryGetValue("piano", out var pr) && Enum.TryParse<Piano>(pr, true, out var pp) && Enum.IsDefined(pp) ? pp : null;
            if (await registro.RegistraAsync(new DatiTentativo(c.Id, TipoTentativo.Rifiutato, c.Created, StripePaymentIntentId: c.PaymentIntentId,
                    Email: c.BillingDetails?.Email ?? c.ReceiptEmail, Piano: piano, ImportoCentesimi: c.Amount, Valuta: c.Currency,
                    Metodo: c.PaymentMethodDetails?.Type, Codice: c.FailureCode,
                    Motivo: TentativoPagamento.MotivoDa(c.FailureCode, null, c.FailureMessage)), ct)) rif++; else gia++;
        }

        await db.SaveChangesAsync(ct);
        // Chi ha poi pagato non va ricontattato: i pagamenti riusciti si ricontrollano a posteriori.
        await RicalcolaRisoltiAsync(ct);
        return new EsitoStorico(abb, rif, gia, altre);
    }

    private async Task RicalcolaRisoltiAsync(CancellationToken ct)
    {
        var pagati = db.Pagamenti.Where(p => p.Stato == StatoPagamento.Pagato).Select(p => new { p.StripeSessionId, p.StripePaymentIntentId, p.Email, p.Piano, p.PagatoIl }).ToList();
        foreach (var p in pagati)
            await registro.RisolviAsync(p.StripeSessionId, p.StripePaymentIntentId, p.Email, p.Piano, p.PagatoIl ?? time.GetUtcNow().UtcDateTime, ct);
        await db.SaveChangesAsync(ct);
    }
}
