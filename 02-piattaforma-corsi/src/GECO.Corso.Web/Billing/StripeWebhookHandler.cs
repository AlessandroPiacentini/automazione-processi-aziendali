using System.Globalization;
using System.Text.Json;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure;
using GECO.Corso.Infrastructure.Mailing;
using GECO.Corso.Infrastructure.Persistence;
using GECO.Corso.Infrastructure.Services;
using GECO.Corso.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace GECO.Corso.Web.Billing;

public enum EsitoWebhook
{
    Elaborato,
    /// <summary>Evento già elaborato: Stripe lo ha rimandato, non si rifà nulla.</summary>
    Duplicato,
    /// <summary>Non riguarda il corso (altra app dello stesso account Stripe) o tipo non gestito.</summary>
    Ignorato,
}

/// <summary>
/// Webhook Stripe del corso. Regole:
/// - firma verificata con EventUtility.ConstructEvent (altrimenti StripeException);
/// - si elaborano solo le sessioni con metadata app=corso e i charge/dispute di pagamenti già nostri
///   (lo stesso account Stripe è condiviso con altre app: si ignora tutto il resto);
/// - ogni evento si elabora una sola volta (tabella StripeEvento, nella stessa transazione);
/// - l'accesso si attiva solo con payment_status=paid (o async_payment_succeeded);
/// - rimborsi e contestazioni si segnalano in admin: l'accesso NON si sospende da solo.
/// </summary>
public class StripeWebhookHandler(
    CorsoDbContext db,
    UserManager<Studente> users,
    InviteService invite,
    IMailSender mail,
    IStripePaymentLookup lookup,
    IStripeAbbonamenti abbonamenti,
    TentativiRegistro tentativi,
    IOptions<StripeOptions> opts,
    IOptions<CorsoOptions> corso,
    TimeProvider time,
    ILogger<StripeWebhookHandler> log)
{
    public const string App = "corso";

    // Un solo webhook alla volta: l'app gira in un processo solo con SQLite, e così due consegne
    // dello stesso evento in parallelo non possono creare due studenti.
    private static readonly SemaphoreSlim Serializza = new(1, 1);

    private DateTime Adesso => time.GetUtcNow().UtcDateTime;

    /// <exception cref="StripeException">Firma non valida o payload illeggibile.</exception>
    public async Task<EsitoWebhook> HandleAsync(string payload, string? signature, CancellationToken ct = default)
    {
        Event ev = EventUtility.ConstructEvent(payload, signature ?? "", opts.Value.WebhookSecret, throwOnApiVersionMismatch: false);

        await Serializza.WaitAsync(ct);
        try
        {
            if (await db.StripeEventi.AnyAsync(e => e.Id == ev.Id, ct))
            {
                log.LogInformation("Stripe webhook duplicato {Tipo} {Id}", ev.Type, ev.Id);
                return EsitoWebhook.Duplicato;
            }

            var mails = new List<MailMessageData>();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var gestito = await ProcessaAsync(ev, payload, mails, ct);
            if (!gestito)
            {
                await tx.RollbackAsync(ct);
                return EsitoWebhook.Ignorato;
            }

            db.StripeEventi.Add(StripeEvento.Create(ev.Id, ev.Type, Adesso));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            // Le email partono solo a transazione chiusa: se qualcosa fallisce prima, Stripe riprova e non ne parte una doppia.
            foreach (var m in mails)
            {
                try { await mail.SendAsync(m, ct); }
                catch (Exception ex) { log.LogWarning(ex, "Email del webhook non inviata (oggetto: {Oggetto})", m.Subject); }
            }

            log.LogInformation("Stripe webhook elaborato {Tipo} {Id}", ev.Type, ev.Id);
            return EsitoWebhook.Elaborato;
        }
        finally { Serializza.Release(); }
    }

    private async Task<bool> ProcessaAsync(Event ev, string payload, List<MailMessageData> mails, CancellationToken ct)
    {
        switch (ev.Type)
        {
            case "checkout.session.completed":
            {
                var s = (Session)ev.Data.Object;
                if (!DelCorso(s)) return false;
                return s.PaymentStatus switch
                {
                    "paid" => await EvadiAsync(s, mails, ct),
                    "unpaid" => await RegistraInAttesaAsync(s, ct),
                    _ => false,
                };
            }
            case "checkout.session.async_payment_succeeded":
            {
                var s = (Session)ev.Data.Object;
                return DelCorso(s) && await EvadiAsync(s, mails, ct);
            }
            case "checkout.session.async_payment_failed":
            {
                var s = (Session)ev.Data.Object;
                return DelCorso(s) && await SegnaFallitoAsync(s, ct);
            }
            case "checkout.session.expired":
            {
                var s = (Session)ev.Data.Object;
                return DelCorso(s) && await RegistraAbbandonoAsync(s, ct);
            }
            case "payment_intent.payment_failed":
                return await RegistraRifiutoAsync(Oggetto(payload), ev.Created, ct);
            // Abbonamenti (pagamento a rate): si leggono dal JSON grezzo, così non dipendono dalla versione API del webhook.
            case "invoice.paid":
                return await RataPagataAsync(Oggetto(payload), mails, ct);
            case "invoice.payment_failed":
                return await RataFallitaAsync(Oggetto(payload), ev.Created, mails, ct);
            case "customer.subscription.deleted":
                return await InterrompiAsync(Str(Oggetto(payload), "id"), mails, ct);
            case "customer.subscription.updated":
            {
                var o = Oggetto(payload);
                return Str(o, "status") == "unpaid" && await InterrompiAsync(Str(o, "id"), mails, ct);
            }
            case "charge.refunded":
                return await RimborsoAsync((Charge)ev.Data.Object, ct);
            case "charge.dispute.created":
                return await ContestazioneAsync((Dispute)ev.Data.Object, ct);
            default:
                return false;
        }
    }

    private static bool DelCorso(Session s)
        => s.Metadata is not null && s.Metadata.TryGetValue("app", out var app) && app == App;

    private static string? Email(Session s)
        => (s.CustomerDetails?.Email ?? s.CustomerEmail) is { Length: > 0 } e ? e.Trim() : null;

    private bool TryPiano(Session s, out Piano piano)
    {
        piano = default;
        return s.Metadata.TryGetValue("piano", out var raw)
               && Enum.TryParse(raw, ignoreCase: true, out piano)
               && Enum.IsDefined(piano);
    }

    private static bool EConsulenza(Session s)
        => s.Metadata is not null && s.Metadata.TryGetValue("tipo", out var t) && t == "consulenza";

    private static bool ESaldo(Session s)
        => s.Metadata is not null && s.Metadata.TryGetValue("tipo", out var t) && t == "saldo";

    private static bool ERate(Session s)
        => s.Metadata is not null && s.Metadata.TryGetValue("tipo", out var t) && t == "rate";

    private static int Intero(Session s, string chiave)
        => s.Metadata.TryGetValue(chiave, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static bool EMisto(Session s)
        => s.Metadata is not null && s.Metadata.TryGetValue("tipo", out var t) && t == "misto";

    private static decimal? OreDi(Session s)
        => s.Metadata.TryGetValue("ore", out var o) && decimal.TryParse(o, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static long Cent(Session s, string chiave)
        => s.Metadata.TryGetValue(chiave, out var v) && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private async Task<Pagamento> TrovaOCreaAsync(Session s, string email, Piano? piano, StatoPagamento stato, CancellationToken ct)
    {
        var p = await db.Pagamenti.FirstOrDefaultAsync(x => x.StripeSessionId == s.Id, ct);
        if (p is null)
        {
            p = Pagamento.Create(s.Id, email, piano, stato, Adesso);
            db.Pagamenti.Add(p);
        }
        p.StripePaymentIntentId = s.PaymentIntentId ?? p.StripePaymentIntentId;
        if (stato == StatoPagamento.Pagato) await tentativi.RisolviAsync(s.Id, s.PaymentIntentId, email, piano, Adesso, ct);
        p.ImportoCentesimi = s.AmountTotal ?? p.ImportoCentesimi;
        p.Valuta = string.IsNullOrEmpty(s.Currency) ? p.Valuta : s.Currency;

        // listino e sconto: lo sconto lo dice Stripe (è lui che ha applicato il coupon), il listino lo dice il nostro link
        p.Tipo = ESaldo(s) ? TipoPagamento.Saldo : EConsulenza(s) ? TipoPagamento.Consulenza : EMisto(s) ? TipoPagamento.Misto : ERate(s) ? TipoPagamento.Rate : TipoPagamento.Corso;
        p.Ore = p.Tipo is TipoPagamento.Consulenza or TipoPagamento.Misto ? OreDi(s) : null;
        if (p.Tipo == TipoPagamento.Rate) { p.RataNumero = 1; p.RateTotali = Intero(s, "rate"); }
        p.ScontoCentesimi = s.TotalDetails?.AmountDiscount ?? Cent(s, "sconto");
        var listino = Cent(s, "listino");
        p.ImportoListinoCentesimi = listino > 0 ? listino : (s.AmountTotal ?? 0) + p.ScontoCentesimi;
        var cd = s.CustomerDetails;
        if (cd is not null)
        {
            var nomeFatt = cd.Name;
            if (!string.IsNullOrWhiteSpace(nomeFatt)) p.Intestatario = nomeFatt.Trim().Length > 200 ? nomeFatt.Trim()[..200] : nomeFatt.Trim();
            if (cd.TaxIds is { Count: > 0 } ids)
            {
                var elenco = string.Join("; ", ids.Select(t => $"{t.Type} {t.Value}"));
                p.PartitaIva = elenco.Length > 80 ? elenco[..80] : elenco;
            }
            if (cd.Address?.Country is { Length: 2 } paese) p.Paese = paese.ToUpperInvariant();
        }
        if (s.Metadata.TryGetValue("nota", out var nota) && !string.IsNullOrWhiteSpace(nota)) p.NotaSconto = nota.Length > 200 ? nota[..200] : nota;
        return p;
    }

    private async Task<bool> RegistraInAttesaAsync(Session s, CancellationToken ct)
    {
        Piano? piano = null;
        if (!EConsulenza(s))
        {
            if (!TryPiano(s, out var pp)) { log.LogWarning("Stripe: sessione {Id} del corso senza piano, ignorata", s.Id); return false; }
            piano = pp;
        }
        if (Email(s) is not { } email) { log.LogWarning("Stripe: sessione {Id} del corso senza email, ignorata", s.Id); return false; }
        var p = await TrovaOCreaAsync(s, email, piano, StatoPagamento.InAttesa, ct);
        if (p.Stato == StatoPagamento.InAttesa) p.Nota = "In attesa di conferma del pagamento";
        return true;
    }

    private async Task<bool> SegnaFallitoAsync(Session s, CancellationToken ct)
    {
        var p = await db.Pagamenti.FirstOrDefaultAsync(x => x.StripeSessionId == s.Id, ct);
        if (p is null)
        {
            Piano? piano = null;
            if (!EConsulenza(s))
            {
                if (!TryPiano(s, out var pp)) return false;
                piano = pp;
            }
            if (Email(s) is not { } email) return false;
            p = await TrovaOCreaAsync(s, email, piano, StatoPagamento.Fallito, ct);
        }
        if (p.Stato == StatoPagamento.Pagato) return true; // già pagato: un tentativo fallito successivo non cambia nulla
        p.Stato = StatoPagamento.Fallito;
        p.Segnala("Pagamento non andato a buon fine");
        return true;
    }

    /// <summary>La sessione di pagamento è scaduta senza che il cliente pagasse: si registra per vederla in admin.</summary>
    private async Task<bool> RegistraAbbandonoAsync(Session s, CancellationToken ct)
    {
        if (await db.Pagamenti.AnyAsync(p => p.StripeSessionId == s.Id && p.Stato == StatoPagamento.Pagato, ct)) return true;
        Piano? piano = TryPiano(s, out var pp) ? pp : null;
        await tentativi.RegistraAsync(new DatiTentativo(
            s.Id, TipoTentativo.Abbandonato, s.Created, StripeSessionId: s.Id, StripePaymentIntentId: s.PaymentIntentId,
            Email: Email(s), Piano: piano, ImportoCentesimi: s.AmountTotal ?? 0, Valuta: s.Currency,
            Motivo: "Ha aperto il pagamento e non l'ha completato"), ct);
        return true;
    }

    /// <summary>Un pagamento con carta (o altro metodo) è stato rifiutato. Si guardano solo quelli creati dal nostro Checkout (metadata app=corso).</summary>
    private async Task<bool> RegistraRifiutoAsync(JsonElement pi, DateTime quando, CancellationToken ct)
    {
        if (Str(pi, "metadata", "app") != App) return false;
        var id = Str(pi, "id");
        if (string.IsNullOrEmpty(id)) return false;
        var addebito = Str(pi, "last_payment_error", "charge");
        var codice = Str(pi, "last_payment_error", "code");
        var declino = Str(pi, "last_payment_error", "decline_code");
        var email = Str(pi, "last_payment_error", "payment_method", "billing_details", "email") ?? Str(pi, "receipt_email");
        var metodo = Str(pi, "last_payment_error", "payment_method", "type") ?? Str(pi, "last_payment_error", "payment_method_type");
        Piano? piano = Enum.TryParse<Piano>(Str(pi, "metadata", "piano"), true, out var p) && Enum.IsDefined(p) ? p : null;
        long.TryParse(Str(pi, "amount"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var importo);
        await tentativi.RegistraAsync(new DatiTentativo(
            addebito ?? $"pi:{id}:{new DateTimeOffset(quando, TimeSpan.Zero).ToUnixTimeSeconds()}", TipoTentativo.Rifiutato, quando,
            StripePaymentIntentId: id, Email: email, Piano: piano, ImportoCentesimi: importo, Valuta: Str(pi, "currency"), Metodo: metodo,
            Codice: declino ?? codice, Motivo: TentativoPagamento.MotivoDa(codice, declino, Str(pi, "last_payment_error", "message"))), ct);
        return true;
    }

    private async Task RegistraRataRifiutataAsync(JsonElement fattura, DateTime quando, Abbonamento? ab, CancellationToken ct)
    {
        var id = Str(fattura, "id");
        if (string.IsNullOrEmpty(id)) return;
        var tentativo = Str(fattura, "attempt_count") ?? "1";
        var prima = Str(fattura, "billing_reason") == "subscription_create";
        long.TryParse(Str(fattura, "amount_due"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var importo);
        await tentativi.RegistraAsync(new DatiTentativo(
            $"{id}#{tentativo}", prima ? TipoTentativo.Rifiutato : TipoTentativo.RataRifiutata, quando,
            Email: ab?.Email ?? Str(fattura, "customer_email"), Piano: ab?.Piano, ImportoCentesimi: importo, Valuta: Str(fattura, "currency"),
            Motivo: prima ? "Prima rata non incassata" : $"Rata non incassata (tentativo {tentativo})"), ct);
    }

    private static string Euro(long centesimi, string valuta) => OrdineCalcolo.Euro(centesimi, valuta);

    private static string NomeMetodo(string? m) => m switch { "card" => "carta", "klarna" => "Klarna", null or "" => "", _ => m };

    /// <summary>Conferma al cliente e avviso ad Alessandro: per ogni pagamento riuscito, corsi e consulenze.</summary>
    private void AggiungiConfermeEAvviso(List<MailMessageData> mails, Pagamento p, string nome, string email, string descrizione, string chiusura, string account)
    {
        var righe = new List<string> { $"Ordine: {descrizione}" };
        if (p.ScontoCentesimi > 0)
        {
            righe.Add($"Prezzo di listino: {Euro(p.ImportoListinoCentesimi, p.Valuta)}");
            righe.Add($"Sconto: -{Euro(p.ScontoCentesimi, p.Valuta)}");
        }
        righe.Add($"Totale pagato: {Euro(p.ImportoCentesimi, p.Valuta)}");
        if (NomeMetodo(p.Metodo) is { Length: > 0 } metodo) righe.Add($"Metodo di pagamento: {metodo}");
        righe.Add($"Numero ordine: {p.Id.ToString("N")[..8].ToUpperInvariant()}");
        righe.Add($"Data: {Fmt.Data(Adesso)}");
        mails.Add(EmailTemplates.ConfermaOrdine(email, nome, descrizione, righe, chiusura));

        if (corso.Value.AdminEmail is { Length: > 0 } admin)
        {
            var interne = new List<string>
            {
                $"Cliente: {nome} <{email}>", $"Cosa: {descrizione}", $"Incassato: {Euro(p.ImportoCentesimi, p.Valuta)}",
            };
            if (p.ScontoCentesimi > 0) interne.Add($"Sconto: {Euro(p.ScontoCentesimi, p.Valuta)} su {Euro(p.ImportoListinoCentesimi, p.Valuta)}{(string.IsNullOrWhiteSpace(p.NotaSconto) ? "" : " (" + p.NotaSconto + ")")}");
            if (NomeMetodo(p.Metodo) is { Length: > 0 } m2) interne.Add($"Metodo: {m2}");
            if (!string.IsNullOrWhiteSpace(p.PartitaIva)) interne.Add($"Azienda: {p.Intestatario} · {p.PartitaIva} ({p.Paese}): servirà una fattura");
            else if (!string.IsNullOrWhiteSpace(p.Paese)) interne.Add($"Paese di fatturazione: {p.Paese}");
            interne.Add($"Account: {account}");
            interne.Add($"Dettagli: {corso.Value.BaseUrl.TrimEnd('/')}/admin/pagamenti");
            mails.Add(EmailTemplates.AvvisoNuovoOrdine(admin, $"Nuovo ordine: {descrizione} ({Euro(p.ImportoCentesimi, p.Valuta)})", interne));
        }
    }

    /// <summary>Un ordine pagato che non si può evadere da solo: avviso ad Alessandro, nessuna email al cliente.</summary>
    private void AvvisaDaRivedere(List<MailMessageData> mails, Pagamento p, string motivo)
    {
        if (corso.Value.AdminEmail is not { Length: > 0 } admin) return;
        mails.Add(EmailTemplates.AvvisoNuovoOrdine(admin, "Ordine pagato da rivedere", new[]
        {
            $"Motivo: {motivo}", $"Email: {p.Email}", $"Incassato: {Euro(p.ImportoCentesimi, p.Valuta)}",
            $"Dettagli: {corso.Value.BaseUrl.TrimEnd('/')}/admin/pagamenti",
        }));
    }

    /// <summary>Pagamento confermato: crea lo studente con il piano pagato, oppure fa l'upgrade se l'email esiste già. Le consulenze non toccano gli account.</summary>
    private async Task<bool> EvadiAsync(Session s, List<MailMessageData> mails, CancellationToken ct)
    {
        if (ESaldo(s)) return await EvadiSaldoAsync(s, mails, ct);
        if (EConsulenza(s)) return await EvadiConsulenzaAsync(s, mails, ct);

        if (!TryPiano(s, out var piano))
        {
            // Pagato ma piano illeggibile: non si attiva nulla, lo vede subito l'admin.
            var email0 = Email(s) ?? "(email mancante)";
            var p0 = await TrovaOCreaAsync(s, email0, Piano.Base, StatoPagamento.Pagato, ct);
            p0.PagatoIl = Adesso;
            p0.Segnala("Pagato ma piano non riconosciuto: nessun accesso creato");
            AvvisaDaRivedere(mails, p0, "piano non riconosciuto: nessun accesso creato");
            return true;
        }

        // Passaggio di piano di chi paga a rate: l'abbonamento a rate si annulla prima di toccare il database. Se Stripe non risponde l'evento
        // fallisce e viene ripetuto (l'annullamento è ripetibile senza effetti), così il cliente non paga più rate dopo aver saldato il resto.
        if (s.Metadata is not null && s.Metadata.TryGetValue("annullaAbbonamento", out var daAnnullare) && !string.IsNullOrEmpty(daAnnullare))
            await abbonamenti.AnnullaAsync(daAnnullare, ct);

        // Piano a rate: la fine dell'abbonamento si programma prima di qualunque modifica al database. Se Stripe non risponde,
        // l'evento fallisce, Stripe lo ripete e non resta un abbonamento senza fine (con il cliente addebitato per sempre).
        if (ERate(s))
        {
            var subId = s.SubscriptionId ?? throw new InvalidOperationException("Sessione a rate senza abbonamento.");
            var nRate = Intero(s, "rate");
            if (nRate < OrdineCalcolo.RateMin || nRate > OrdineCalcolo.RateMax) throw new InvalidOperationException("Numero di rate non valido nella sessione.");
            await abbonamenti.ProgrammaFineAsync(subId, nRate, ct);
        }

        var email = Email(s);
        var p = await TrovaOCreaAsync(s, email ?? "(email mancante)", piano, StatoPagamento.Pagato, ct);
        if (p.Stato == StatoPagamento.Pagato && p.PagatoIl is not null) return true; // già evaso

        p.Stato = StatoPagamento.Pagato;
        p.PagatoIl = Adesso;
        if (p.StripePaymentIntentId is { } pi)
        {
            try { p.Metodo = await lookup.GetPaymentMethodTypeAsync(pi, ct); }
            catch (Exception ex) { log.LogWarning(ex, "Stripe: metodo di pagamento non leggibile per {Id}", s.Id); }
        }

        if (email is null)
        {
            p.Segnala("Pagato ma senza email: nessun accesso creato");
            AvvisaDaRivedere(mails, p, "pagato ma senza email: nessun accesso creato");
            return true;
        }

        var studente = await users.FindByEmailAsync(email);
        var baseUrl = corso.Value.BaseUrl.TrimEnd('/');
        var conOre = p.Tipo == TipoPagamento.Misto && p.Ore is > 0;
        var descrizione = $"Italian AI Specialist: piano {piano}"
            + (conOre ? $" + Consulenza con Alessandro Piacentini: {OrdineCalcolo.Ore(p.Ore!.Value)}" : "")
            + (p.Tipo == TipoPagamento.Rate
                ? $", pagamento in {p.RateTotali} rate mensili da {Euro(Cent(s, "rata") is > 0 and var rt ? rt : p.ImportoCentesimi, p.Valuta)}"
                  + (Cent(s, "anticipo") is > 0 and var ant ? $" con un anticipo di {Euro(ant, p.Valuta)}" : "")
                : "");
        string account, chiusura, nomeCliente;
        if (studente is null)
        {
            var nome = (s.CustomerDetails?.Name is { Length: > 0 } n ? n : email.Split('@')[0]).Trim();
            studente = Studente.Create(email, nome, piano, Adesso);
            var esito = await users.CreateAsync(studente); // senza password: la sceglie con l'invito
            if (!esito.Succeeded)
                throw new InvalidOperationException("Creazione studente fallita: " + string.Join("; ", esito.Errors.Select(e => e.Code)));
            var link = await invite.BuildInviteLinkAsync(studente);
            mails.Add(EmailTemplates.Invito(email, nome, link));
            db.Eventi.Add(Evento.Create(TipoEvento.InvitoInviato, Adesso, studente.Id, dettaglio: "dopo pagamento"));
            account = "nuovo account creato, invito inviato";
            chiusura = "Ti arriva un'altra email con il link per scegliere la password e iniziare. Se non la vedi, guarda nello spam.";
            nomeCliente = nome;
        }
        else if (studente.Stato == StatoStudente.Sospeso)
        {
            p.Segnala("Pagato da uno studente sospeso: piano non modificato");
            account = "studente sospeso: piano NON modificato, da rivedere";
            chiusura = "Ti scriviamo a breve per attivare l'accesso.";
            nomeCliente = studente.Nome;
        }
        else if (studente.SoloModuli || (int)piano > (int)studente.Piano)
        {
            // chi aveva solo moduli scelti passa al piano pagato; i moduli già concessi restano aperti
            var prima = studente.SoloModuli ? "moduli scelti" : studente.Piano.ToString();
            studente.SoloModuli = false;
            studente.Piano = piano;
            await users.UpdateAsync(studente);
            db.Eventi.Add(Evento.Create(TipoEvento.PianoCambiato, Adesso, studente.Id, dettaglio: $"{prima} -> {piano} (pagamento)"));
            mails.Add(EmailTemplates.PianoAggiornato(email, studente.Nome, piano.ToString(), baseUrl + "/"));
            LessonAccessService.Invalida();
            account = $"esistente, piano {prima} -> {piano}";
            chiusura = "Il tuo piano è già attivo: entra nel corso per trovare le nuove lezioni.";
            nomeCliente = studente.Nome;
        }
        else
        {
            p.Segnala($"Lo studente ha già il piano {studente.Piano}: nessuna modifica");
            account = $"esistente, ha già il piano {studente.Piano}: nessuna modifica, da rivedere";
            chiusura = "Hai già questo piano: ti scriviamo a breve per chiarire.";
            nomeCliente = studente.Nome;
        }

        p.StudenteId = studente.Id;
        if (s.Metadata.TryGetValue("annullaAbbonamento", out var sostituito) && !string.IsNullOrEmpty(sostituito))
        {
            var vecchio = await db.Abbonamenti.FirstOrDefaultAsync(a => a.StripeSubscriptionId == sostituito, ct);
            if (vecchio is not null && vecchio.Stato == StatoAbbonamento.InCorso)
            {
                vecchio.Stato = StatoAbbonamento.Sostituito;
                vecchio.DaRivedere = false;
                vecchio.Nota = $"Sostituito dal passaggio a {piano}: rate già pagate scalate dal prezzo";
            }
            LessonAccessService.Invalida();
        }
        if (p.Tipo == TipoPagamento.Rate && s.SubscriptionId is { Length: > 0 } idAbb
            && !await db.Abbonamenti.AnyAsync(a => a.StripeSubscriptionId == idAbb, ct))
        {
            var rata = Cent(s, "rata") is > 0 and var r ? r : p.ImportoCentesimi;
            db.Abbonamenti.Add(Abbonamento.Create(idAbb, s.CustomerId, email, piano, p.RateTotali ?? 0, rata, p.Valuta, Adesso, studente.Id,
                Cent(s, "anticipo"), s.Metadata.TryGetValue("progressivo", out var prog) && prog == "1"));
            LessonAccessService.Invalida();
        }
        db.Eventi.Add(Evento.Create(TipoEvento.PagamentoRicevuto, Adesso, studente.Id, dettaglio: $"{piano} {(p.Metodo ?? "")}".Trim()));
        if (p.Tipo == TipoPagamento.Rate)
        {
            chiusura += $" Le altre {Math.Max((p.RateTotali ?? 1) - 1, 0)} rate vengono addebitate ogni mese in automatico, fino all'ultima.";
            if (s.Metadata.TryGetValue("progressivo", out var prg) && prg == "1")
                chiusura += " Le lezioni si sbloccano man mano che paghi le rate: ora trovi le prime, le altre si aprono a ogni rata.";
        }
        if (conOre) chiusura += " Per la consulenza ti scriviamo a breve per fissare insieme l'appuntamento.";
        AggiungiConfermeEAvviso(mails, p, nomeCliente, email, descrizione, chiusura, account);
        return true;
    }

    /// <summary>
    /// Saldo anticipato del residuo di un piano a rate. L'abbonamento si annulla PRIMA di toccare il database (se Stripe non risponde l'evento
    /// viene ripetuto), poi l'abbonamento risulta completato e tutto il corso si apre.
    /// </summary>
    private async Task<bool> EvadiSaldoAsync(Session s, List<MailMessageData> mails, CancellationToken ct)
    {
        var sub = s.Metadata.TryGetValue("annullaAbbonamento", out var v) ? v : null;
        if (string.IsNullOrEmpty(sub)) throw new InvalidOperationException("Saldo senza abbonamento.");
        await abbonamenti.AnnullaAsync(sub, ct);

        var email = Email(s) ?? "(email mancante)";
        Piano? piano = TryPiano(s, out var pp) ? pp : null;
        var p = await TrovaOCreaAsync(s, email, piano, StatoPagamento.Pagato, ct);
        if (p.Stato == StatoPagamento.Pagato && p.PagatoIl is not null) return true; // già evaso

        p.Stato = StatoPagamento.Pagato;
        p.PagatoIl = Adesso;
        if (p.StripePaymentIntentId is { } pi)
        {
            try { p.Metodo = await lookup.GetPaymentMethodTypeAsync(pi, ct); }
            catch (Exception ex) { log.LogWarning(ex, "Stripe: metodo di pagamento non leggibile per {Id}", s.Id); }
        }

        var ab = await db.Abbonamenti.FirstOrDefaultAsync(a => a.StripeSubscriptionId == sub, ct);
        var account = "abbonamento non trovato: da rivedere";
        var nome = (s.CustomerDetails?.Name is { Length: > 0 } n ? n : email.Split('@')[0]).Trim();
        if (ab is not null)
        {
            var residue = Math.Max(ab.RateTotali - ab.RatePagate, 0);
            p.StudenteId = ab.StudenteId;
            p.RateTotali = ab.RateTotali;
            ab.RatePagate = ab.RateTotali;
            ab.Stato = StatoAbbonamento.Completato;
            ab.UltimoPagamentoIl = Adesso;
            ab.DaRivedere = false;
            ab.Nota = $"Saldato in anticipo il {Adesso:dd/MM/yyyy} ({residue} rate residue)";
            await RiattivaSeSospesoPerRataAsync(ab, mails, "saldo");
            account = "piano saldato: abbonamento completato, tutto il corso aperto";
            if (ab.StudenteId is { } id && await users.FindByIdAsync(id.ToString()) is { } st) nome = st.Nome;
        }
        LessonAccessService.Invalida();
        db.Eventi.Add(Evento.Create(TipoEvento.PagamentoRicevuto, Adesso, p.StudenteId, dettaglio: $"saldo piano {piano} {(p.Metodo ?? "")}".Trim()));
        AggiungiConfermeEAvviso(mails, p, nome, email, $"Italian AI Specialist: saldo del piano {piano}",
            "Hai saldato in anticipo tutte le rate che mancavano: non verranno addebitate altre rate e tutto il corso è aperto.", account);
        return true;
    }

    /// <summary>Riattiva l'accesso se era stato sospeso per una rata non pagata (non tocca le sospensioni fatte a mano).</summary>
    private async Task RiattivaSeSospesoPerRataAsync(Abbonamento ab, List<MailMessageData> mails, string motivo)
    {
        if (!ab.SospesoPerRata) return;
        ab.SospesoPerRata = false;
        if (ab.StudenteId is not { } id || await users.FindByIdAsync(id.ToString()) is not { } st) return;
        if (st.Stato != StatoStudente.Sospeso) return;
        st.Stato = StatoStudente.Attivo;
        await users.UpdateAsync(st);
        await users.UpdateSecurityStampAsync(st);
        db.Eventi.Add(Evento.Create(TipoEvento.Riattivato, Adesso, st.Id, dettaglio: motivo));
        mails.Add(EmailTemplates.AccessoRiattivato(ab.Email, st.Nome));
        LessonAccessService.Invalida();
    }

    /// <summary>Sospende l'accesso per una rata non pagata. Restituisce cosa è successo, per l'avviso ad Alessandro.</summary>
    private async Task<string> SospendiPerRataAsync(Abbonamento ab, List<MailMessageData> mails)
    {
        if (ab.StudenteId is not { } id || await users.FindByIdAsync(id.ToString()) is not { } st) return "nessun account collegato";
        if (await users.IsInRoleAsync(st, "Admin")) return "è un amministratore: non sospeso";
        if (st.Stato != StatoStudente.Attivo) return "era già sospeso";
        st.Stato = StatoStudente.Sospeso;
        await users.UpdateAsync(st);
        await users.UpdateSecurityStampAsync(st);   // chiude le sessioni aperte entro 1 minuto
        ab.SospesoPerRata = true;
        db.Eventi.Add(Evento.Create(TipoEvento.Sospeso, Adesso, st.Id, dettaglio: "rata non pagata"));
        mails.Add(EmailTemplates.RataNonPagata(ab.Email, st.Nome));
        LessonAccessService.Invalida();
        return "accesso sospeso (si riattiva da solo al pagamento della rata)";
    }

    /// <summary>Ore di consulenza pagate: nessun account creato, nessun piano cambiato. Conferma al cliente e avviso ad Alessandro.</summary>
    private async Task<bool> EvadiConsulenzaAsync(Session s, List<MailMessageData> mails, CancellationToken ct)
    {
        var email = Email(s);
        var p = await TrovaOCreaAsync(s, email ?? "(email mancante)", null, StatoPagamento.Pagato, ct);
        if (p.Stato == StatoPagamento.Pagato && p.PagatoIl is not null) return true; // già evaso

        p.Stato = StatoPagamento.Pagato;
        p.PagatoIl = Adesso;
        if (p.StripePaymentIntentId is { } pi)
        {
            try { p.Metodo = await lookup.GetPaymentMethodTypeAsync(pi, ct); }
            catch (Exception ex) { log.LogWarning(ex, "Stripe: metodo di pagamento non leggibile per {Id}", s.Id); }
        }

        var ore = p.Ore ?? 0;
        var descrizione = $"Consulenza con Alessandro Piacentini: {OrdineCalcolo.Ore(ore)}";
        if (email is null)
        {
            p.Segnala("Consulenza pagata ma senza email: nessuna conferma inviata");
            AvvisaDaRivedere(mails, p, "consulenza pagata ma senza email");
            return true;
        }

        var studente = await users.FindByEmailAsync(email);
        p.StudenteId = studente?.Id;                       // solo per collegarla: nessuna modifica all'account
        var nome = (s.CustomerDetails?.Name is { Length: > 0 } n ? n : studente?.Nome ?? email.Split('@')[0]).Trim();
        db.Eventi.Add(Evento.Create(TipoEvento.PagamentoRicevuto, Adesso, studente?.Id, dettaglio: $"consulenza {OrdineCalcolo.Ore(ore)} {(p.Metodo ?? "")}".Trim()));
        AggiungiConfermeEAvviso(mails, p, nome, email, descrizione,
            "Ti scriviamo a breve per fissare insieme l'appuntamento.",
            studente is null ? "nessun account (cliente senza accesso al corso)" : $"esistente ({studente.Piano}), nessuna modifica");
        return true;
    }

    // ------------------------------------------------------------------ pagamento a rate (abbonamenti)

    private static JsonElement Oggetto(string payload)
        => JsonDocument.Parse(payload).RootElement.GetProperty("data").GetProperty("object").Clone();

    private static string? Str(JsonElement e, params string[] percorso)
    {
        foreach (var chiave in percorso)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(chiave, out var prossimo)) return null;
            e = prossimo;
        }
        return e.ValueKind switch { JsonValueKind.String => e.GetString(), JsonValueKind.Number => e.GetRawText(), _ => null };
    }

    /// <summary>L'abbonamento di una fattura: campo «subscription» (API vecchie) o «parent.subscription_details» (API nuove).</summary>
    private static string? SubDi(JsonElement fattura)
        => Str(fattura, "subscription") ?? Str(fattura, "parent", "subscription_details", "subscription");

    private void AvvisoAdmin(List<MailMessageData> mails, string oggetto, IEnumerable<string> righe)
    {
        if (corso.Value.AdminEmail is { Length: > 0 } admin) mails.Add(EmailTemplates.AvvisoNuovoOrdine(admin, oggetto, righe));
    }

    /// <summary>Una rata dei mesi successivi è stata incassata. La prima rata è già registrata con il pagamento iniziale.</summary>
    private async Task<bool> RataPagataAsync(JsonElement fattura, List<MailMessageData> mails, CancellationToken ct)
    {
        if (SubDi(fattura) is not { } sub) return false;
        var ab = await db.Abbonamenti.FirstOrDefaultAsync(a => a.StripeSubscriptionId == sub, ct);
        if (ab is null) return false;
        if (Str(fattura, "billing_reason") == "subscription_create") return false;
        var idFattura = Str(fattura, "id") ?? throw new InvalidOperationException("Fattura senza id.");
        if (await db.Pagamenti.AnyAsync(x => x.StripeSessionId == idFattura, ct)) return true;

        ab.RatePagate++;
        ab.UltimoPagamentoIl = Adesso;
        if (ab.SospesoPerRata) { ab.DaRivedere = false; ab.Nota = $"Rata pagata il {Adesso:dd/MM/yyyy}: accesso riattivato"; }
        await RiattivaSeSospesoPerRataAsync(ab, mails, "rata pagata");
        LessonAccessService.Invalida();                         // con la rata si aprono altre lezioni
        var importo = long.TryParse(Str(fattura, "amount_paid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ap) && ap > 0 ? ap : ab.RataCentesimi;
        var p = Pagamento.Create(idFattura, ab.Email, ab.Piano, StatoPagamento.Pagato, Adesso);
        p.Tipo = TipoPagamento.Rate;
        p.ImportoCentesimi = importo;
        p.ImportoListinoCentesimi = importo;
        p.Valuta = Str(fattura, "currency") ?? ab.Valuta;
        p.PagatoIl = Adesso;
        p.StudenteId = ab.StudenteId;
        p.RataNumero = ab.RatePagate;
        p.RateTotali = ab.RateTotali;
        db.Pagamenti.Add(p);

        if (ab.RatePagate >= ab.RateTotali && ab.Stato == StatoAbbonamento.InCorso)
        {
            ab.Stato = StatoAbbonamento.Completato;
            // Rete di sicurezza: anche se la fine programmata non scattasse, non parte una rata in più.
            try { await abbonamenti.AnnullaAsync(sub, ct); }
            catch (Exception ex) { log.LogWarning(ex, "Abbonamento {Sub}: annullamento dopo l'ultima rata non riuscito (la fine programmata lo chiude comunque)", sub); }
            AvvisoAdmin(mails, $"Rate completate: {ab.Email}", new[]
            {
                $"Cliente: {ab.Email}", $"Piano: {ab.Piano}", $"Rate pagate: {ab.RatePagate} di {ab.RateTotali}",
                $"Dettagli: {corso.Value.BaseUrl.TrimEnd('/')}/admin/pagamenti",
            });
        }
        return true;
    }

    /// <summary>Una rata dei mesi successivi non è stata incassata: l'accesso si sospende subito e si riattiva da solo quando la rata viene pagata (Stripe riprova da solo).</summary>
    private async Task<bool> RataFallitaAsync(JsonElement fattura, DateTime quando, List<MailMessageData> mails, CancellationToken ct)
    {
        if (SubDi(fattura) is not { } sub) return false;
        var ab = await db.Abbonamenti.FirstOrDefaultAsync(a => a.StripeSubscriptionId == sub, ct);
        var nostra = ab is not null
                     || Str(fattura, "parent", "subscription_details", "metadata", "app") == App
                     || Str(fattura, "subscription_details", "metadata", "app") == App;
        if (nostra) await RegistraRataRifiutataAsync(fattura, quando, ab, ct);
        if (ab is null || ab.Stato != StatoAbbonamento.InCorso) return nostra;
        ab.DaRivedere = true;
        ab.Nota = $"Rata non pagata il {Adesso:dd/MM/yyyy} (rate pagate: {ab.RatePagate} di {ab.RateTotali})";
        var account = await SospendiPerRataAsync(ab, mails);
        AvvisoAdmin(mails, $"Rata non pagata: {ab.Email}", new[]
        {
            $"Cliente: {ab.Email}", $"Piano: {ab.Piano}", $"Rate pagate: {ab.RatePagate} di {ab.RateTotali}", $"Account: {account}",
            "Stripe riprova ad addebitare da solo. Se la rata viene pagata l'accesso torna attivo; se alla fine non riesce, l'abbonamento si annulla.",
            $"Dettagli: {corso.Value.BaseUrl.TrimEnd('/')}/admin/pagamenti",
        });
        return true;
    }

    /// <summary>
    /// L'abbonamento è finito. Se tutte le rate erano pagate è la fine normale e l'accesso resta; altrimenti
    /// (rata non pagata, abbonamento annullato prima) l'accesso dello studente viene sospeso.
    /// </summary>
    private async Task<bool> InterrompiAsync(string? sub, List<MailMessageData> mails, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(sub)) return false;
        var ab = await db.Abbonamenti.FirstOrDefaultAsync(a => a.StripeSubscriptionId == sub, ct);
        if (ab is null) return false;
        if (ab.Stato != StatoAbbonamento.InCorso) return true;
        if (ab.RatePagate >= ab.RateTotali) { ab.Stato = StatoAbbonamento.Completato; return true; }

        ab.Stato = StatoAbbonamento.Interrotto;
        ab.SospesoPerRata = false;
        ab.DaRivedere = true;
        ab.Nota = $"Interrotto con {ab.RatePagate} rate pagate su {ab.RateTotali}";
        var account = "nessun account collegato";
        if (ab.StudenteId is { } id && await users.FindByIdAsync(id.ToString()) is { } st)
        {
            if (await users.IsInRoleAsync(st, "Admin")) account = "è un amministratore: non sospeso";
            else if (st.Stato == StatoStudente.Attivo)
            {
                st.Stato = StatoStudente.Sospeso;
                await users.UpdateAsync(st);
                await users.UpdateSecurityStampAsync(st);   // chiude le sessioni aperte entro 1 minuto
                db.Eventi.Add(Evento.Create(TipoEvento.Sospeso, Adesso, st.Id, dettaglio: "rate non pagate"));
                LessonAccessService.Invalida();
                mails.Add(EmailTemplates.RateInterrotte(ab.Email, st.Nome));
                account = "accesso sospeso";
            }
            else account = "era già sospeso";
        }
        AvvisoAdmin(mails, $"Pagamento a rate interrotto: {ab.Email}", new[]
        {
            $"Cliente: {ab.Email}", $"Piano: {ab.Piano}", $"Rate pagate: {ab.RatePagate} di {ab.RateTotali}", $"Account: {account}",
            $"Dettagli: {corso.Value.BaseUrl.TrimEnd('/')}/admin/pagamenti",
        });
        return true;
    }

    private async Task<bool> RimborsoAsync(Charge c, CancellationToken ct)
    {
        var p = await PerPaymentIntentAsync(c.PaymentIntentId, ct);
        if (p is null) return false; // non è un pagamento del corso

        p.ImportoRimborsatoCentesimi = c.AmountRefunded;
        p.RimborsatoIl = Adesso;
        if (c.AmountRefunded >= c.Amount && c.Amount > 0)
        {
            p.Stato = StatoPagamento.Rimborsato;
            p.Segnala("Rimborsato: decidi tu se sospendere l'accesso");
        }
        else
        {
            p.Segnala("Rimborso parziale");
        }
        db.Eventi.Add(Evento.Create(TipoEvento.PagamentoRimborsato, Adesso, p.StudenteId, dettaglio: $"{c.AmountRefunded} {c.Currency}"));
        return true;
    }

    private async Task<bool> ContestazioneAsync(Dispute d, CancellationToken ct)
    {
        var p = await PerPaymentIntentAsync(d.PaymentIntentId, ct);
        if (p is null) return false;

        p.Stato = StatoPagamento.Contestato;
        p.Segnala("Contestazione aperta (chargeback)");
        db.Eventi.Add(Evento.Create(TipoEvento.PagamentoContestato, Adesso, p.StudenteId));
        return true;
    }

    private Task<Pagamento?> PerPaymentIntentAsync(string? paymentIntentId, CancellationToken ct)
        => string.IsNullOrEmpty(paymentIntentId)
            ? Task.FromResult<Pagamento?>(null)
            : db.Pagamenti.FirstOrDefaultAsync(x => x.StripePaymentIntentId == paymentIntentId, ct);
}
