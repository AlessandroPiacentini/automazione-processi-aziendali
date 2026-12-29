using System.Globalization;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace GECO.Corso.Web.Billing;

/// <summary>Sezione "Stripe" della configurazione. Solo chiavi di TEST finché Alessandro non decide diversamente.</summary>
/// <summary>Piano Starter: prezzo fisso deciso da noi (non c'è un prezzo su Stripe), pagamento singolo.</summary>
public class StarterOptions
{
    public const string Section = "Starter";
    public long PrezzoCentesimi { get; set; } = 29700;
    public string Valuta { get; set; } = "eur";
    public string Nome { get; set; } = "Italian AI Specialist: piano Starter";
    public string Descrizione { get; set; } = "Moduli 1 e 2 del corso e registrazione del webinar. Accesso senza scadenza.";
}

public class StripeOptions
{
    public const string Section = "Stripe";

    public bool Enabled { get; set; }
    public string SecretKey { get; set; } = "";
    public string WebhookSecret { get; set; } = "";
    public StripePricesOptions Prices { get; set; } = new();
    public StripeLookupKeysOptions LookupKeys { get; set; } = new();
    /// <summary>
    /// Casella di accettazione dei termini nel Checkout. Stripe la accetta solo se nel Dashboard (Impostazioni, dettagli pubblici)
    /// c'è l'URL dei termini di servizio: senza, TUTTI i link di pagamento falliscono. Per questo è spenta di default.
    /// </summary>
    public bool RequireTerms { get; set; }
    public string StatementDescriptorSuffix { get; set; } = "CORSO AI";
    /// <summary>Per sicurezza le chiavi live sono rifiutate. Si cambia solo con una decisione esplicita.</summary>
    public bool AllowLiveKeys { get; set; }
    /// <summary>Validità del link. Stripe vuole una scadenza STRETTAMENTE inferiore a 24 ore: il massimo è 1435 minuti.</summary>
    public int CheckoutValidityMinutes { get; set; } = 1435;

    public bool IsLiveKey => SecretKey.StartsWith("sk_live_", StringComparison.Ordinal) || SecretKey.StartsWith("rk_live_", StringComparison.Ordinal);

    /// <summary>Blocca l'avvio se è configurata una chiave live senza consenso esplicito.</summary>
    public void Validate()
    {
        if (Enabled && IsLiveKey && !AllowLiveKeys)
            throw new InvalidOperationException("Stripe: chiave LIVE rifiutata. Usa una chiave di test (sk_test_...).");
    }

    /// <summary>Id del prezzo impostato a mano in configurazione (facoltativo: di norma si cerca per lookup key).</summary>
    public string? PriceFor(Piano piano) => piano switch
    {
        Piano.Base => Prices.Base,
        Piano.Avanzato => Prices.Avanzato,
        Piano.Pro => Prices.Pro,
        _ => null,
    };

    public string LookupKeyFor(Piano piano) => piano switch
    {
        Piano.Base => LookupKeys.Base,
        Piano.Avanzato => LookupKeys.Avanzato,
        Piano.Pro => LookupKeys.Pro,
        _ => throw new ArgumentOutOfRangeException(nameof(piano)),
    };
}

/// <summary>Id dei prezzi, se si vuole forzarli. Vuoti = si usano le lookup key.</summary>
public class StripePricesOptions
{
    public string Base { get; set; } = "";
    public string Avanzato { get; set; } = "";
    public string Pro { get; set; } = "";
}

/// <summary>Lookup key dei prezzi su Stripe: gli stessi in test e in live, così non si copiano id tra ambienti.</summary>
public class StripeLookupKeysOptions
{
    public string Base { get; set; } = "corso_base";
    public string Avanzato { get; set; } = "corso_avanzato";
    public string Pro { get; set; } = "corso_pro";
}

public record CheckoutLink(string Url, string SessionId, DateTime ScadeIl);

public interface IBillingService
{
    bool IsEnabled { get; }

    /// <summary>Crea una Checkout Session (pagamento singolo) per il piano e ne restituisce l'URL da mandare allo studente.</summary>
    Task<CheckoutLink> CreateCheckoutLinkAsync(string email, Piano piano, string creatoDa, Guid? studenteId, CancellationToken ct = default);

    /// <summary>Link pubblico di vendita. Se l'email è nota (link mandato dopo una call) arriva già compilata e bloccata in Stripe; altrimenti la chiede Stripe.</summary>
    Task<CheckoutLink> CreateSalesCheckoutAsync(Piano piano, string? email = null, CancellationToken ct = default);

    /// <summary>Passaggio a un piano superiore: si paga solo la differenza dei prezzi. L'email è quella dello studente e non si può cambiare nel Checkout.</summary>
    Task<CheckoutLink> CreateUpgradeCheckoutAsync(string email, Guid studenteId, Piano da, Piano a, CancellationToken ct = default);

    /// <summary>Passaggio di piano di chi paga a rate: il prezzo del piano nuovo meno quanto ha già versato. A pagamento riuscito l'abbonamento a rate si annulla.</summary>
    Task<CheckoutLink> CreateUpgradeConCreditoAsync(string email, Guid studenteId, Piano da, Piano a, long pagatoCentesimi, string subscriptionId, CancellationToken ct = default);

    /// <summary>
    /// Pagamento di un ordine di un link firmato: un piano o ore di consulenza, con sconto in euro. Il prezzo lo calcola il server
    /// (OrdineCalcolo); lo sconto compare in Stripe come riga «Sconto» (un coupon a uso singolo creato al momento).
    /// </summary>
    Task<CheckoutLink> CreateOrderCheckoutAsync(OrdineLink ordine, CancellationToken ct = default);

    /// <summary>Saldo anticipato del residuo di un piano a rate: un pagamento unico. A pagamento riuscito l'abbonamento si annulla e tutto il corso si apre.</summary>
    Task<CheckoutLink> CreateSaldoCheckoutAsync(string email, Guid? studenteId, Piano piano, long importoCentesimi, string valuta, int rateResidue, string subscriptionId, CancellationToken ct = default);

    /// <summary>Prezzi dei piani (in cache 10 minuti). Null se i pagamenti sono spenti o Stripe non risponde: la UI nasconde i prezzi.</summary>
    Task<Listino?> GetListinoAsync(CancellationToken ct = default);
}

public class DisabledBillingService : IBillingService
{
    public bool IsEnabled => false;

    public Task<CheckoutLink> CreateCheckoutLinkAsync(string email, Piano piano, string creatoDa, Guid? studenteId, CancellationToken ct = default)
        => throw new NotSupportedException("I pagamenti non sono abilitati (Stripe:Enabled e chiavi mancanti).");

    public Task<CheckoutLink> CreateSalesCheckoutAsync(Piano piano, string? email = null, CancellationToken ct = default)
        => throw new NotSupportedException("I pagamenti non sono abilitati (Stripe:Enabled e chiavi mancanti).");

    public Task<CheckoutLink> CreateUpgradeCheckoutAsync(string email, Guid studenteId, Piano da, Piano a, CancellationToken ct = default)
        => throw new NotSupportedException("I pagamenti non sono abilitati (Stripe:Enabled e chiavi mancanti).");

    public Task<CheckoutLink> CreateUpgradeConCreditoAsync(string email, Guid studenteId, Piano da, Piano a, long pagatoCentesimi, string subscriptionId, CancellationToken ct = default)
        => throw new NotSupportedException("I pagamenti non sono abilitati (Stripe:Enabled e chiavi mancanti).");

    public Task<CheckoutLink> CreateSaldoCheckoutAsync(string email, Guid? studenteId, Piano piano, long importoCentesimi, string valuta, int rateResidue, string subscriptionId, CancellationToken ct = default)
        => throw new NotSupportedException("I pagamenti non sono abilitati (Stripe:Enabled e chiavi mancanti).");

    public Task<CheckoutLink> CreateOrderCheckoutAsync(OrdineLink ordine, CancellationToken ct = default)
        => throw new NotSupportedException("I pagamenti non sono abilitati (Stripe:Enabled e chiavi mancanti).");

    public Task<Listino?> GetListinoAsync(CancellationToken ct = default) => Task.FromResult<Listino?>(null);
}

/// <summary>Quale metodo ha usato il cliente (carta, klarna, ...). Dietro un'interfaccia perché nei test non c'è rete.</summary>
public interface IStripePaymentLookup
{
    Task<string?> GetPaymentMethodTypeAsync(string paymentIntentId, CancellationToken ct = default);
}

/// <summary>Crea il client Stripe. Dietro un'interfaccia perché i test sostituiscono l'HTTP e non toccano la rete.</summary>
public interface IStripeClientFactory
{
    StripeClient Create(string apiKey);
}

public class DefaultStripeClientFactory : IStripeClientFactory
{
    public StripeClient Create(string apiKey)
    {
        // Solo per le prove sul proprio PC: STRIPE_API_BASE punta a un finto Stripe locale. Vale solo per indirizzi locali
        // e mai con chiavi live, così non può deviare pagamenti veri.
        var baza = Environment.GetEnvironmentVariable("STRIPE_API_BASE");
        if (!string.IsNullOrWhiteSpace(baza) && !apiKey.Contains("_live_", StringComparison.Ordinal)
            && Uri.TryCreate(baza, UriKind.Absolute, out var uri) && uri.IsLoopback)
            return new StripeClient(new StripeClientOptions { ApiKey = apiKey, ApiBase = baza.TrimEnd('/') });
        return new(apiKey);
    }
}

public class StripePaymentLookup(IOptions<StripeOptions> opts, IStripeClientFactory clients) : IStripePaymentLookup
{
    public async Task<string?> GetPaymentMethodTypeAsync(string paymentIntentId, CancellationToken ct = default)
    {
        var client = clients.Create(opts.Value.SecretKey);
        var pi = await new PaymentIntentService(client).GetAsync(paymentIntentId,
            new PaymentIntentGetOptions { Expand = ["latest_charge"] }, cancellationToken: ct);
        return pi.LatestCharge?.PaymentMethodDetails?.Type ?? pi.PaymentMethodTypes?.FirstOrDefault();
    }
}

public class StripeService(IOptions<StripeOptions> opts, IOptions<CorsoOptions> corso, TimeProvider time, IStripeClientFactory clients, IMemoryCache cache, IOptions<ConsulenzaOptions> consulenza, IOptions<StarterOptions> starter) : IBillingService
{
    private readonly StripeOptions _o = opts.Value;

    public bool IsEnabled => _o.Enabled && !string.IsNullOrWhiteSpace(_o.SecretKey);

    public Task<CheckoutLink> CreateCheckoutLinkAsync(string email, Piano piano, string creatoDa, Guid? studenteId, CancellationToken ct = default)
        => CreaSessioneAsync(email, piano, creatoDa, studenteId, null, ct);

    public Task<CheckoutLink> CreateSalesCheckoutAsync(Piano piano, string? email = null, CancellationToken ct = default)
        => CreaSessioneAsync(email, piano, string.IsNullOrWhiteSpace(email) ? "vetrina" : "link-vendita", null, null, ct);

    public async Task<CheckoutLink> CreateSaldoCheckoutAsync(string email, Guid? studenteId, Piano piano, long importoCentesimi, string valuta, int rateResidue, string subscriptionId, CancellationToken ct = default)
    {
        if (importoCentesimi < OrdineCalcolo.MinimoStripeCentesimi) throw new InvalidOperationException("Residuo troppo basso per un pagamento.");
        var client = clients.Create(_o.SecretKey);
        var baseUrl = corso.Value.BaseUrl.TrimEnd('/');
        var scade = time.GetUtcNow().UtcDateTime.AddMinutes(Math.Clamp(_o.CheckoutValidityMinutes, 30, 1435));
        var metadata = new Dictionary<string, string>
        {
            ["app"] = "corso", ["tipo"] = "saldo", ["piano"] = piano.ToString(), ["creatoDa"] = "saldo",
            ["annullaAbbonamento"] = subscriptionId,                                              // a pagamento riuscito l'abbonamento a rate si chiude
            ["rateResidue"] = rateResidue.ToString(CultureInfo.InvariantCulture),
        };
        if (studenteId is { } id) metadata["studenteId"] = id.ToString();
        var options = new SessionCreateOptions
        {
            Mode = "payment",
            CustomerEmail = email.Trim(),
            Locale = "it",
            LineItems =
            [
                new SessionLineItemOptions
                {
                    Quantity = 1,
                    PriceData = new SessionLineItemPriceDataOptions
                    {
                        Currency = string.IsNullOrEmpty(valuta) ? "eur" : valuta, UnitAmount = importoCentesimi,
                        ProductData = new SessionLineItemPriceDataProductDataOptions
                        {
                            Name = $"Italian AI Specialist: saldo del piano {piano}",
                            Description = $"Le {rateResidue} rate che mancano, pagate in una volta. Dopo il pagamento non verranno addebitate altre rate.",
                        },
                    },
                },
            ],
            SuccessUrl = $"{baseUrl}/pagamento/ricevuto?session_id={{CHECKOUT_SESSION_ID}}",
            CancelUrl = $"{baseUrl}/pagamento/annullato",
            ExpiresAt = scade,
            Metadata = metadata,
            PaymentIntentData = new SessionPaymentIntentDataOptions
            {
                StatementDescriptorSuffix = _o.StatementDescriptorSuffix,
                Metadata = new Dictionary<string, string>(metadata),
            },
        };
        AggiungiFatturazioneECondizioni(options, true, false, baseUrl);
        var session = await new SessionService(client).CreateAsync(options, cancellationToken: ct);
        return new CheckoutLink(session.Url, session.Id, scade);
    }

    public async Task<CheckoutLink> CreateUpgradeConCreditoAsync(string email, Guid studenteId, Piano da, Piano a, long pagatoCentesimi, string subscriptionId, CancellationToken ct = default)
    {
        var listino = (await GetListinoAsync(ct) ?? throw new InvalidOperationException("Prezzi non disponibili su Stripe.")).ConCredito(da, pagatoCentesimi);
        var diff = listino.Differenza(da, a) ?? throw new InvalidOperationException($"Nessun passaggio possibile da {da} a {a} (già pagato troppo?).");
        return await CreaSessioneAsync(email, a, "upgrade", studenteId, (da, diff), ct, subscriptionId, pagatoCentesimi);
    }

    public async Task<CheckoutLink> CreateUpgradeCheckoutAsync(string email, Guid studenteId, Piano da, Piano a, CancellationToken ct = default)
    {
        var listino = await GetListinoAsync(ct) ?? throw new InvalidOperationException("Prezzi non disponibili su Stripe.");
        var diff = listino.Differenza(da, a) ?? throw new InvalidOperationException($"Nessun passaggio possibile da {da} a {a}.");
        return await CreaSessioneAsync(email, a, "upgrade", studenteId, (da, diff), ct);
    }

    /// <summary>
    /// Piano a rate: un abbonamento mensile con l'importo scelto. Stripe non permette di fissare la fine dal Checkout:
    /// la fine dopo l'ultima rata la programma il webhook appena il pagamento è confermato (IStripeAbbonamenti).
    /// </summary>
    private async Task<CheckoutLink> CreateRateCheckoutAsync(OrdineLink o, CancellationToken ct)
    {
        var r = OrdineCalcolo.Calcola(o, await GetListinoAsync(ct), consulenza.Value);
        if (!r.Ok) throw new InvalidOperationException(r.Errore);

        var client = clients.Create(_o.SecretKey);
        var baseUrl = corso.Value.BaseUrl.TrimEnd('/');
        var scade = time.GetUtcNow().UtcDateTime.AddMinutes(Math.Clamp(_o.CheckoutValidityMinutes, 30, 1435));
        var metadata = new Dictionary<string, string>
        {
            ["app"] = "corso", ["tipo"] = "rate", ["creatoDa"] = "link-firmato", ["piano"] = o.Piano!.Value.ToString(),
            ["rate"] = r.Rate.ToString(CultureInfo.InvariantCulture), ["rata"] = r.Rata.ToString(CultureInfo.InvariantCulture),
        };
        if (r.Anticipo > 0) metadata["anticipo"] = r.Anticipo.ToString(CultureInfo.InvariantCulture);
        if (o.Progressivo) metadata["progressivo"] = "1";
        if (!string.IsNullOrWhiteSpace(o.Nota)) metadata["nota"] = o.Nota.Trim();

        var options = new SessionCreateOptions
        {
            Mode = "subscription",
            CustomerEmail = string.IsNullOrWhiteSpace(o.Email) ? null : o.Email.Trim(),
            Locale = "it",
            LineItems =
            [
                new SessionLineItemOptions
                {
                    Quantity = 1,
                    PriceData = new SessionLineItemPriceDataOptions
                    {
                        Currency = r.Valuta, UnitAmount = r.Rata,
                        Recurring = new SessionLineItemPriceDataRecurringOptions { Interval = "month", IntervalCount = 1 },
                        ProductData = new SessionLineItemPriceDataProductDataOptions
                        {
                            Name = $"Italian AI Specialist: piano {o.Piano}, pagamento a rate",
                            Description = $"{r.Rate} rate mensili da {OrdineCalcolo.Euro(r.Rata, r.Valuta)}",
                        },
                    },
                },
            ],
            SuccessUrl = $"{baseUrl}/pagamento/ricevuto?tipo=rate&session_id={{CHECKOUT_SESSION_ID}}",
            CancelUrl = $"{baseUrl}/pagamento/annullato",
            ExpiresAt = scade,
            Metadata = metadata,
            SubscriptionData = new SessionSubscriptionDataOptions { Metadata = new Dictionary<string, string>(metadata) },
        };
        // Anticipo: una riga una tantum nello stesso Checkout, che si addebita con la prima rata (e non si ripete).
        if (r.Anticipo > 0)
            options.LineItems.Add(new SessionLineItemOptions
            {
                Quantity = 1,
                PriceData = new SessionLineItemPriceDataOptions
                {
                    Currency = r.Valuta, UnitAmount = r.Anticipo,
                    ProductData = new SessionLineItemPriceDataProductDataOptions { Name = $"Anticipo, piano {o.Piano}" },
                },
            });
        AggiungiFatturazioneECondizioni(options, true, false, baseUrl, r.Rate, o.Progressivo);
        var session = await new SessionService(client).CreateAsync(options, cancellationToken: ct);
        return new CheckoutLink(session.Url, session.Id, scade);
    }

    public async Task<CheckoutLink> CreateOrderCheckoutAsync(OrdineLink o, CancellationToken ct = default)
    {
        if (o.Tipo == TipoOrdine.Rate) return await CreateRateCheckoutAsync(o, ct);
        var cons = consulenza.Value;
        var conCorso = o.Tipo != TipoOrdine.Consulenza;
        var conOre = o.Tipo != TipoOrdine.Corso;
        var listino = conCorso ? await GetListinoAsync(ct) : null;
        var r = OrdineCalcolo.Calcola(o, listino, cons);
        if (!r.Ok) throw new InvalidOperationException(r.Errore);

        var client = clients.Create(_o.SecretKey);
        var baseUrl = corso.Value.BaseUrl.TrimEnd('/');
        var scade = time.GetUtcNow().UtcDateTime.AddMinutes(Math.Clamp(_o.CheckoutValidityMinutes, 30, 1435));
        var tipo = o.Tipo switch { TipoOrdine.Consulenza => "consulenza", TipoOrdine.Misto => "misto", _ => "corso" };
        var metadata = new Dictionary<string, string>
        {
            ["app"] = "corso", ["tipo"] = tipo, ["creatoDa"] = "link-firmato",
            ["listino"] = r.Listino.ToString(CultureInfo.InvariantCulture), ["sconto"] = r.Sconto.ToString(CultureInfo.InvariantCulture),
        };
        if (conCorso) metadata["piano"] = o.Piano!.Value.ToString();
        if (conOre) metadata["ore"] = o.Ore!.Value.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(o.Nota)) metadata["nota"] = o.Nota.Trim();

        // Una riga per ogni cosa venduta: il cliente vede il corso e la consulenza separati, poi lo sconto e il totale.
        var righe = new List<SessionLineItemOptions>();
        if (conCorso) righe.Add(await RigaPianoAsync(client, o.Piano!.Value, ct));
        if (conOre)
            righe.Add(new SessionLineItemOptions
            {
                Quantity = 1,
                PriceData = new SessionLineItemPriceDataOptions
                {
                    Currency = r.Valuta, UnitAmount = r.Consulenza,
                    ProductData = new SessionLineItemPriceDataProductDataOptions
                    {
                        Name = $"{cons.Descrizione}: {OrdineCalcolo.Ore(o.Ore!.Value)}",
                        Description = $"{OrdineCalcolo.Euro(cons.PrezzoOraCentesimi, cons.Valuta)} all'ora",
                    },
                },
            });

        var options = new SessionCreateOptions
        {
            Mode = "payment",
            CustomerEmail = string.IsNullOrWhiteSpace(o.Email) ? null : o.Email.Trim(),
            Locale = "it",
            LineItems = righe,
            SuccessUrl = $"{baseUrl}/pagamento/ricevuto?tipo={tipo}&session_id={{CHECKOUT_SESSION_ID}}",
            CancelUrl = $"{baseUrl}/pagamento/annullato",
            ExpiresAt = scade,
            Metadata = metadata,
            PaymentIntentData = new SessionPaymentIntentDataOptions
            {
                StatementDescriptorSuffix = _o.StatementDescriptorSuffix,
                Metadata = new Dictionary<string, string>(metadata),
            },
        };
        AggiungiFatturazioneECondizioni(options, conCorso, conOre, baseUrl);
        if (r.Sconto > 0)
        {
            // Il cliente vede il prezzo di listino, la riga «Sconto» e il totale. Un coupon per pagamento, usabile una volta sola.
            var coupon = await new CouponService(client).CreateAsync(new CouponCreateOptions
            {
                AmountOff = r.Sconto, Currency = r.Valuta, Duration = "once", MaxRedemptions = 1, Name = "Sconto",
                RedeemBy = scade.AddMinutes(10), Metadata = new Dictionary<string, string> { ["app"] = "corso" },
            }, cancellationToken: ct);
            options.Discounts = [new SessionDiscountOptions { Coupon = coupon.Id }];
        }
        var session = await new SessionService(client).CreateAsync(options, cancellationToken: ct);
        return new CheckoutLink(session.Url, session.Id, scade);
    }

    /// <summary>
    /// Testo vicino al pulsante «Paga»: accettazione dei termini e, per il corso registrato, la richiesta di accesso immediato con perdita
    /// del recesso (art. 16 lett. m, Dir. 2011/83/UE). La casella vera e propria c'è solo con Stripe:RequireTerms (serve l'URL dei termini nel Dashboard).
    /// </summary>
    public static string TestoCondizioni(bool corso, bool consulenza, string baseUrl, int rate = 0, bool progressivo = false)
    {
        var termini = $"[Termini e condizioni]({baseUrl.TrimEnd('/')}/termini)";
        const string testoCorso = "chiedi di avere subito l'accesso al corso e riconosci che, una volta attivato l'accesso, perdi il diritto di recesso di 14 giorni";
        const string testoConsulenza = "hai 14 giorni per recedere; se chiedi di iniziare prima, in caso di recesso paghi la parte di consulenza già svolta";
        if (rate > 0)
            return $"Pagando accetti i {termini}. Pagamento a rate: ogni mese ti viene addebitata la rata in automatico, per {rate} mesi in tutto; dopo l'ultima rata l'abbonamento termina da solo. Se una rata non viene pagata, l'accesso al corso può essere sospeso.{(progressivo ? " Le lezioni si sbloccano man mano che le rate vengono pagate." : "")} Se acquisti come consumatore, {testoCorso}.";
        if (corso && consulenza)
            return $"Pagando accetti i {termini}. Se acquisti come consumatore: per il corso {testoCorso}; per la consulenza {testoConsulenza}.";
        if (consulenza) return $"Pagando accetti i {termini}. Se acquisti come consumatore {testoConsulenza}.";
        return $"Pagando accetti i {termini}. Se acquisti come consumatore, {testoCorso}.";
    }

    /// <summary>Indirizzo di fatturazione, partita IVA facoltativa (aziende) e testo delle condizioni. Il cliente Stripe viene sempre creato, così i dati restano.</summary>
    private void AggiungiFatturazioneECondizioni(SessionCreateOptions options, bool corso, bool consulenza, string baseUrl, int rate = 0, bool progressivo = false)
    {
        options.BillingAddressCollection = "required";
        if (options.Mode != "subscription") options.CustomerCreation = "always";   // in abbonamento il cliente Stripe c'è già, e il parametro non è ammesso
        options.TaxIdCollection = new SessionTaxIdCollectionOptions { Enabled = true };
        var testo = TestoCondizioni(corso, consulenza, baseUrl, rate, progressivo);
        if (_o.RequireTerms)
        {
            // Con la casella il testo sta accanto alla casella: sopra «Paga» sarebbe un doppione.
            options.ConsentCollection = new SessionConsentCollectionOptions { TermsOfService = "required" };
            options.CustomText = new SessionCustomTextOptions { TermsOfServiceAcceptance = new SessionCustomTextTermsOfServiceAcceptanceOptions { Message = testo } };
        }
        else
            options.CustomText = new SessionCustomTextOptions { Submit = new SessionCustomTextSubmitOptions { Message = testo } };
    }

    public async Task<Listino?> GetListinoAsync(CancellationToken ct = default)
    {
        if (!IsEnabled) return null;
        if (cache.TryGetValue("stripe-listino", out Listino? c) && c is not null) return c;
        try
        {
            var client = clients.Create(_o.SecretKey);
            var servizio = new PriceService(client);
            var prezzi = new Dictionary<Piano, PrezzoPiano>();
            foreach (var piano in new[] { Piano.Base, Piano.Avanzato, Piano.Pro })
            {
                Price? p = _o.PriceFor(piano) is { Length: > 0 } fisso
                    ? await servizio.GetAsync(fisso, cancellationToken: ct)
                    : (await servizio.ListAsync(new PriceListOptions { LookupKeys = [_o.LookupKeyFor(piano)], Active = true, Limit = 1 }, cancellationToken: ct)).Data.FirstOrDefault();
                if (p?.UnitAmount is { } importo) prezzi[piano] = new PrezzoPiano(importo, p.Currency);
            }
            prezzi[Piano.Starter] = new PrezzoPiano(starter.Value.PrezzoCentesimi, starter.Value.Valuta);   // fisso, non viene da Stripe
            var l = new Listino(prezzi);
            cache.Set("stripe-listino", l, TimeSpan.FromMinutes(10));
            return l;
        }
        catch (StripeException) { return null; }
    }

    private async Task<CheckoutLink> CreaSessioneAsync(string? email, Piano piano, string creatoDa, Guid? studenteId, (Piano Da, PrezzoPiano Importo)? upgrade, CancellationToken ct,
        string? annullaAbbonamento = null, long creditoCentesimi = 0)
    {
        var client = clients.Create(_o.SecretKey);

        var baseUrl = corso.Value.BaseUrl.TrimEnd('/');
        var scade = time.GetUtcNow().UtcDateTime.AddMinutes(Math.Clamp(_o.CheckoutValidityMinutes, 30, 1435));
        var metadata = new Dictionary<string, string>
        {
            ["app"] = "corso",
            ["piano"] = piano.ToString(),
            ["creatoDa"] = creatoDa,
        };
        if (studenteId is { } id) metadata["studenteId"] = id.ToString();
        if (upgrade is { } up) metadata["upgradeDa"] = up.Da.ToString();
        if (!string.IsNullOrEmpty(annullaAbbonamento))
        {
            metadata["annullaAbbonamento"] = annullaAbbonamento;                                     // a pagamento riuscito l'abbonamento a rate si chiude
            metadata["creditoRate"] = creditoCentesimi.ToString(CultureInfo.InvariantCulture);
        }

        var riga = upgrade is { } u
            ? new SessionLineItemOptions
            {
                Quantity = 1,
                PriceData = new SessionLineItemPriceDataOptions
                {
                    Currency = u.Importo.Valuta,
                    UnitAmount = u.Importo.Centesimi,
                    ProductData = new SessionLineItemPriceDataProductDataOptions
                    {
                        Name = $"Italian AI Specialist: passaggio da {u.Da} a {piano}",
                        Description = creditoCentesimi > 0 ? "Prezzo del piano meno le rate già pagate" : "Differenza di prezzo tra i due piani",
                    },
                },
            }
            : await RigaPianoAsync(client, piano, ct);

        var options = new SessionCreateOptions
        {
            Mode = "payment", // pagamento singolo: niente metodo salvato, così Klarna "Paga in 3" resta disponibile
            // PaymentMethodTypes volutamente non impostato: metodi dinamici dal Dashboard (carta, Klarna, wallet).
            CustomerEmail = string.IsNullOrWhiteSpace(email) ? null : email.Trim(),
            Locale = "it",
            LineItems = [riga],
            SuccessUrl = $"{baseUrl}/pagamento/ricevuto?session_id={{CHECKOUT_SESSION_ID}}",
            CancelUrl = $"{baseUrl}/pagamento/annullato",
            ExpiresAt = scade,
            Metadata = metadata,
            PaymentIntentData = new SessionPaymentIntentDataOptions
            {
                StatementDescriptorSuffix = _o.StatementDescriptorSuffix,
                Metadata = new Dictionary<string, string>(metadata),
            },
        };
        AggiungiFatturazioneECondizioni(options, true, false, baseUrl);

        var session = await new SessionService(client).CreateAsync(options, cancellationToken: ct);
        return new CheckoutLink(session.Url, session.Id, scade);
    }

    /// <summary>La riga del piano nel Checkout: prezzo su Stripe per Base, Avanzato e Pro; per lo Starter un importo fisso nostro.</summary>
    private async Task<SessionLineItemOptions> RigaPianoAsync(StripeClient client, Piano piano, CancellationToken ct)
        => piano == Piano.Starter
            ? new SessionLineItemOptions
            {
                Quantity = 1,
                PriceData = new SessionLineItemPriceDataOptions
                {
                    Currency = starter.Value.Valuta, UnitAmount = starter.Value.PrezzoCentesimi,
                    ProductData = new SessionLineItemPriceDataProductDataOptions { Name = starter.Value.Nome, Description = starter.Value.Descrizione },
                },
            }
            : new SessionLineItemOptions { Price = await ResolvePriceIdAsync(client, piano, ct), Quantity = 1 };

    /// <summary>
    /// Id del prezzo: se è in configurazione si usa quello, altrimenti si cerca su Stripe per lookup key
    /// (corso_base / corso_avanzato / corso_pro) e si tiene in memoria 10 minuti. I prezzi non si copiano tra test e live.
    /// </summary>
    private async Task<string> ResolvePriceIdAsync(StripeClient client, Piano piano, CancellationToken ct)
    {
        if (_o.PriceFor(piano) is { Length: > 0 } fisso) return fisso;

        var chiave = _o.LookupKeyFor(piano);
        if (cache.TryGetValue("stripe-price:" + chiave, out string? id) && !string.IsNullOrEmpty(id)) return id;

        var lista = await new PriceService(client).ListAsync(
            new PriceListOptions { LookupKeys = [chiave], Active = true, Limit = 1 }, cancellationToken: ct);
        var prezzo = lista.Data.FirstOrDefault()
            ?? throw new InvalidOperationException(
                $"Su Stripe non c'è un prezzo attivo con lookup key '{chiave}' (piano {piano}). Crealo nella dashboard di Stripe o imposta Stripe:Prices:{piano}.");
        cache.Set("stripe-price:" + chiave, prezzo.Id, TimeSpan.FromMinutes(10));
        return prezzo.Id;
    }
}


/// <summary>
/// Operazioni sull'abbonamento di un piano a rate. Dietro un'interfaccia perché nei test non c'è rete.
/// </summary>
public interface IStripeAbbonamenti
{
    /// <summary>Fa finire l'abbonamento da solo dopo l'ultima rata (cancel_at a metà dell'ultimo periodo, così l'ultima fattura esce e non ne esce una in più).</summary>
    Task ProgrammaFineAsync(string subscriptionId, int rate, CancellationToken ct = default);
    /// <summary>Annulla subito l'abbonamento, senza altre fatture: rete di sicurezza dopo l'ultima rata pagata.</summary>
    Task AnnullaAsync(string subscriptionId, CancellationToken ct = default);
}

public class StripeAbbonamenti(IOptions<StripeOptions> opts, IStripeClientFactory clients) : IStripeAbbonamenti
{
    public async Task ProgrammaFineAsync(string subscriptionId, int rate, CancellationToken ct = default)
    {
        var servizio = new SubscriptionService(clients.Create(opts.Value.SecretKey));
        var sub = await servizio.GetAsync(subscriptionId, cancellationToken: ct);
        var fine = sub.StartDate.AddMonths(rate - 1).AddDays(15);
        await servizio.UpdateAsync(subscriptionId, new SubscriptionUpdateOptions { CancelAt = fine, ProrationBehavior = "none" }, cancellationToken: ct);
    }

    public async Task AnnullaAsync(string subscriptionId, CancellationToken ct = default)
    {
        var servizio = new SubscriptionService(clients.Create(opts.Value.SecretKey));
        var attuale = await servizio.GetAsync(subscriptionId, cancellationToken: ct);
        if (attuale.Status == "canceled") return;                                                     // già annullato (evento ripetuto): niente da fare
        // una rata non pagata resterebbe aperta e verrebbe addebitata: si annulla (il residuo si paga con il saldo)
        try
        {
            var fatture = new InvoiceService(clients.Create(opts.Value.SecretKey));
            foreach (var f in (await fatture.ListAsync(new InvoiceListOptions { Subscription = subscriptionId, Status = "open", Limit = 20 }, cancellationToken: ct)).Data)
                await fatture.VoidInvoiceAsync(f.Id, cancellationToken: ct);
        }
        catch (StripeException) { /* best effort: l'abbonamento si annulla comunque */ }
        await servizio.CancelAsync(subscriptionId, new SubscriptionCancelOptions { InvoiceNow = false, Prorate = false }, cancellationToken: ct);
    }
}
