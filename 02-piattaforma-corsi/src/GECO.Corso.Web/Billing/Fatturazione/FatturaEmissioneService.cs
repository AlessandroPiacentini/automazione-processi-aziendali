using System.Globalization;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GECO.Corso.Web.Billing.Fatturazione;

public record EsitoEmissioni(int Emesse, int InErrore);

/// <summary>
/// Per ogni pagamento incassato emette UNA fattura in GECO.Fatturazione.
/// Non sta nel webhook: se Fatturazione è spento il pagamento resta valido e la fattura parte al giro successivo.
/// La chiave di idempotenza <c>corso-&lt;id pagamento&gt;</c> garantisce che non nasca mai una seconda fattura per lo stesso pagamento.
/// </summary>
public class FatturaEmissioneService(
    CorsoDbContext db,
    IFatturazioneClient fatturazione,
    IDatiClienteStripe stripe,
    IOptions<FatturazioneOptions> opts,
    IOptions<ConsulenzaOptions> consulenza,
    TimeProvider time,
    ILogger<FatturaEmissioneService> log)
{
    private readonly FatturazioneOptions _o = opts.Value;

    public async Task<EsitoEmissioni> EmettiPendentiAsync(CancellationToken ct = default)
    {
        if (!_o.Configurato) return new(0, 0);
        var da = _o.EmettiDa!.Value;
        var pendenti = await db.Pagamenti
            .Where(p => p.Stato == StatoPagamento.Pagato && p.FatturaId == null && p.FatturaTentativi < _o.TentativiMax
                        && (p.PagatoIl ?? p.CreatoIl) >= da)
            .OrderBy(p => p.PagatoIl ?? p.CreatoIl).Take(20).ToListAsync(ct);

        int emesse = 0, errori = 0;
        foreach (var p in pendenti)
        {
            try { await EmettiAsync(p, ct); emesse++; }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                errori++;
                p.FatturaTentativi += (e as FatturazioneException)?.Definitivo == true ? _o.TentativiMax : 1;
                p.FatturaErrore = e.Message.Length > 500 ? e.Message[..500] : e.Message;
                if (p.FatturaTentativi >= _o.TentativiMax) p.Segnala("Fattura non emessa: " + p.FatturaErrore);
                log.LogWarning(e, "Fattura del pagamento {Id} non emessa (tentativo {N})", p.Id, p.FatturaTentativi);
                await db.SaveChangesAsync(ct);
            }
        }
        return new(emesse, errori);
    }

    private async Task EmettiAsync(Pagamento p, CancellationToken ct)
    {
        var dati = await stripe.LeggiAsync(p.StripeSessionId, ct);
        var nome = !string.IsNullOrWhiteSpace(p.Intestatario) ? p.Intestatario : dati?.Nome;
        if (string.IsNullOrWhiteSpace(nome)) nome = p.Email;

        var righe = CostruisciRighe(p);
        var totale = p.ImportoCentesimi / 100m;
        var piva = SoloPartitaIva(p.PartitaIva);

        // Cliente: stesso id per tutti i pagamenti della stessa email, altrimenti ne nascerebbe uno nuovo a ogni rata.
        var clienteId = p.FatturaClienteId
            ?? await db.Pagamenti.Where(x => x.Email == p.Email && x.FatturaClienteId != null).Select(x => x.FatturaClienteId).FirstOrDefaultAsync(ct);
        if (clienteId is null && piva is null)
        {
            var nuovo = await fatturazione.CreaClienteAsync(new FtClienteNuovo(nome, null, dati?.Indirizzo, dati?.Citta, dati?.Cap, NomePaese(dati?.Paese ?? p.Paese)), ct);
            clienteId = nuovo.Id;
        }
        if (clienteId is { } cid) { p.FatturaClienteId = cid; await db.SaveChangesAsync(ct); }

        var richiesta = new FtCreaFattura
        {
            ClienteId = clienteId,
            RagioneSociale = clienteId is null ? nome : null,
            PartitaIVA = clienteId is null ? piva : null,
            DataFattura = DateOnly.FromDateTime(p.PagatoIl ?? p.CreatoIl),
            ContoCorrenteId = _o.ContoCorrenteId,
            IvaEsente = true,
            Causale = Causale(p),
            TotaleAtteso = totale,
            Righe = righe,
        };
        var esito = await fatturazione.CreaFatturaAsync(richiesta, "corso-" + p.Id.ToString("N"), ct);

        p.FatturaId = esito.Id;
        p.FatturaNumero = esito.NumeroFattura;
        p.FatturaEmessaIl = time.GetUtcNow().UtcDateTime;
        p.FatturaErrore = null;
        await db.SaveChangesAsync(ct);
        log.LogInformation("Fattura {Numero} emessa per il pagamento {Id}", esito.NumeroFattura, p.Id);
    }

    public List<FtRiga> CostruisciRighe(Pagamento p)
    {
        var tariffa = consulenza.Value.PrezzoOraCentesimi;
        var piano = p.Piano?.ToString() ?? "";
        string Corso(string coda = "") => $"Corso Italian AI Specialist, piano {piano}{coda}";
        var righe = new List<FtRiga>();

        switch (p.Tipo)
        {
            case TipoPagamento.Rate:
                righe.Add(new(Corso($", rata {p.RataNumero} di {p.RateTotali}"), 1, p.ImportoCentesimi / 100m));
                return righe;
            case TipoPagamento.Saldo:
                righe.Add(new(Corso(", saldo anticipato delle rate residue"), 1, p.ImportoCentesimi / 100m));
                return righe;
        }

        var listino = p.ImportoListinoCentesimi > 0 ? p.ImportoListinoCentesimi : p.ImportoCentesimi + p.ScontoCentesimi;
        long consulenzaCent = 0;
        // Fatturazione rifiuta i prezzi negativi (422): lo sconto non è una riga a parte, ma riduce il prezzo della riga.
        var conCorso = p.Tipo is TipoPagamento.Corso or TipoPagamento.Misto;
        if (p.Tipo is TipoPagamento.Consulenza or TipoPagamento.Misto && p.Ore is { } ore && ore > 0)
        {
            consulenzaCent = (long)Math.Round(ore * tariffa, MidpointRounding.AwayFromZero);
            var ore2 = ore.ToString("0.##", CultureInfo.InvariantCulture);
            if (p.ScontoCentesimi > 0 && !conCorso)
                righe.Add(new($"Consulenza con Alessandro Piacentini, {ore2} ore (tariffa {tariffa / 100m:0.##} EUR/ora, prezzo scontato)", 1, (consulenzaCent - p.ScontoCentesimi) / 100m));
            else
                righe.Add(new($"Consulenza con Alessandro Piacentini, {ore2} ore ({tariffa / 100m:0.##} EUR/ora)", ore, tariffa / 100m));
        }
        if (conCorso)
            righe.Add(new(Corso(p.ScontoCentesimi > 0 ? ", prezzo scontato" : ""), 1, (listino - consulenzaCent - p.ScontoCentesimi) / 100m));

        // Rete di sicurezza: se le righe non sommano a quanto ha pagato il cliente, una riga sola per l'importo vero.
        var somma = righe.Sum(r => Math.Round(r.Quantita * r.PrezzoUnitario, 2, MidpointRounding.AwayFromZero));
        if (righe.Count == 0 || somma != p.ImportoCentesimi / 100m)
            return [new(p.Tipo == TipoPagamento.Consulenza ? "Consulenza con Alessandro Piacentini" : Corso(), 1, p.ImportoCentesimi / 100m)];
        return righe;
    }

    private static string Causale(Pagamento p) => p.Tipo switch
    {
        TipoPagamento.Consulenza => "Consulenza, pagamento online",
        TipoPagamento.Rate => "Corso, rata pagata online",
        _ => "Corso Italian AI Specialist, pagamento online",
    };

    /// <summary>«eu_vat IT0123…; ch_vat …» → il primo valore, senza il tipo.</summary>
    public static string? SoloPartitaIva(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var primo = s.Split(';')[0].Trim();
        var spazio = primo.IndexOf(' ');
        var v = spazio > 0 ? primo[(spazio + 1)..].Trim() : primo;
        return v.Length == 0 ? null : v;
    }

    private static string? NomePaese(string? codice) => codice?.ToUpperInvariant() switch
    {
        null or "" => null, "IT" => "Italia", "CH" => "Svizzera", "SM" => "San Marino", "FR" => "Francia", "DE" => "Germania",
        "ES" => "Spagna", "AT" => "Austria", "BE" => "Belgio", "NL" => "Paesi Bassi", "LU" => "Lussemburgo", var altro => altro,
    };
}

/// <summary>Ogni minuto controlla i pagamenti incassati senza fattura. Errori di rete non fermano mai il servizio.</summary>
public class FatturaEmissioneWorker(IServiceScopeFactory scopes, IOptions<FatturazioneOptions> opts, ILogger<FatturaEmissioneWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!opts.Value.Configurato) { log.LogInformation("Emissione automatica delle fatture spenta (Fatturazione non configurata)."); return; }
        var attesa = TimeSpan.FromSeconds(Math.Max(15, opts.Value.IntervalloSecondi));
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(attesa, stop);
                await using var scope = scopes.CreateAsyncScope();
                var r = await scope.ServiceProvider.GetRequiredService<FatturaEmissioneService>().EmettiPendentiAsync(stop);
                if (r.Emesse + r.InErrore > 0) log.LogInformation("Fatture: {Emesse} emesse, {Errori} in errore.", r.Emesse, r.InErrore);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception e) { log.LogWarning(e, "Giro di emissione fatture non riuscito: si riprova."); }
        }
    }
}
