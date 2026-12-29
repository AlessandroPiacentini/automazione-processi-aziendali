using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace GECO.Corso.Web.Billing.Fatturazione;

public record DatiClienteStripe(string? Nome, string? Indirizzo, string? Citta, string? Cap, string? Paese);

/// <summary>Nome e indirizzo di fatturazione come li ha scritti il cliente nel pagamento. Restano solo in Stripe: il portale non li salva.</summary>
public interface IDatiClienteStripe
{
    Task<DatiClienteStripe?> LeggiAsync(string riferimentoStripe, CancellationToken ct = default);
}

public class DatiClienteStripeLookup(IOptions<StripeOptions> opts, IStripeClientFactory clients) : IDatiClienteStripe
{
    public async Task<DatiClienteStripe?> LeggiAsync(string riferimento, CancellationToken ct = default)
    {
        var client = clients.Create(opts.Value.SecretKey);
        if (riferimento.StartsWith("cs_", StringComparison.Ordinal))
        {
            var s = await new SessionService(client).GetAsync(riferimento, cancellationToken: ct);
            var cd = s.CustomerDetails;
            return cd is null ? null : Da(cd.Name, cd.Address?.Line1, cd.Address?.Line2, cd.Address?.City, cd.Address?.PostalCode, cd.Address?.Country);
        }
        if (riferimento.StartsWith("in_", StringComparison.Ordinal))      // rata di un abbonamento: l'id è quello della fattura Stripe
        {
            var f = await new InvoiceService(client).GetAsync(riferimento, cancellationToken: ct);
            var a = f.CustomerAddress;
            return Da(f.CustomerName, a?.Line1, a?.Line2, a?.City, a?.PostalCode, a?.Country);
        }
        return null;
    }

    private static DatiClienteStripe Da(string? nome, string? l1, string? l2, string? citta, string? cap, string? paese)
        => new(nome?.Trim(), string.Join(", ", new[] { l1, l2 }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim())) is { Length: > 0 } ind ? ind : null,
               citta?.Trim(), cap?.Trim(), paese?.Trim().ToUpperInvariant());
}
