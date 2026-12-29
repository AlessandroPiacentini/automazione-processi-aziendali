using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using GECO.Corso.Web.Billing;
using GECO.Corso.Web.Billing.Fatturazione;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GECO.Corso.IntegrationTests.Billing;

public class FatturaEmissioneTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly CorsoDbContext _db;
    private readonly FakeFatturazione _ft = new();
    private readonly FakeStripe _stripe = new();
    private static readonly DateTime Adesso = new(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);

    public FatturaEmissioneTests()
    {
        _conn.Open();
        _db = new CorsoDbContext(new DbContextOptionsBuilder<CorsoDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private FatturaEmissioneService Servizio(bool configurato = true) => new(_db, _ft, _stripe,
        Options.Create(new FatturazioneOptions
        {
            Enabled = configurato, ClientSecret = "x", ContoCorrenteId = Guid.NewGuid(), EmettiDa = new DateTime(2026, 12, 29, 0, 0, 0, DateTimeKind.Utc), TentativiMax = 3,
        }),
        Options.Create(new ConsulenzaOptions()), new FixedTime(Adesso), NullLogger<FatturaEmissioneService>.Instance);

    private Pagamento Pag(string sess, string email, TipoPagamento tipo, long importo, Piano? piano = Piano.Avanzato, long listino = 0, long sconto = 0,
        decimal? ore = null, int? rata = null, int? rate = null, DateTime? pagato = null)
    {
        var p = Pagamento.Create(sess, email, piano, StatoPagamento.Pagato, Adesso);
        p.Tipo = tipo; p.ImportoCentesimi = importo; p.ImportoListinoCentesimi = listino; p.ScontoCentesimi = sconto;
        p.Ore = ore; p.RataNumero = rata; p.RateTotali = rate; p.PagatoIl = pagato ?? Adesso; p.Intestatario = "Mario Rossi";
        _db.Pagamenti.Add(p); _db.SaveChanges();
        return p;
    }

    [Fact]
    public async Task Corso_con_sconto_emette_una_fattura_esente_con_righe_che_tornano()
    {
        var p = Pag("cs_1", "a@x.it", TipoPagamento.Corso, 129900, listino: 149900, sconto: 20000);
        var r = await Servizio().EmettiPendentiAsync();
        Assert.Equal(1, r.Emesse);
        var f = Assert.Single(_ft.Fatture);
        Assert.True(f.Corpo.IvaEsente);
        Assert.Equal(1299m, f.Corpo.TotaleAtteso);
        Assert.Equal(1299m, f.Corpo.Righe.Sum(x => x.Quantita * x.PrezzoUnitario));
        Assert.Equal("corso-" + p.Id.ToString("N"), f.Chiave);
        var db = await _db.Pagamenti.AsNoTracking().SingleAsync(x => x.Id == p.Id);
        Assert.Equal("0031/2026", db.FatturaNumero);
        Assert.NotNull(db.FatturaId);
    }

    [Fact]
    public async Task Consulenza_ore_per_tariffa_meno_sconto()
    {
        Pag("cs_2", "b@x.it", TipoPagamento.Consulenza, 49900, piano: null, listino: 59700, sconto: 9800, ore: 3m);
        await Servizio().EmettiPendentiAsync();
        var righe = Assert.Single(_ft.Fatture).Corpo.Righe;
        var riga = Assert.Single(righe);   // Fatturazione rifiuta i prezzi negativi: niente riga di sconto
        Assert.Equal(1m, riga.Quantita);
        Assert.Equal(499m, riga.PrezzoUnitario);
        Assert.Contains("scontato", riga.Descrizione);
    }

    [Fact]
    public async Task Nessuna_riga_ha_prezzo_negativo_con_sconto()
    {
        Pag("cs_14", "z@x.it", TipoPagamento.Corso, 24900, piano: Piano.Base, listino: 29700, sconto: 4800);
        await Servizio().EmettiPendentiAsync();
        var righe = Assert.Single(_ft.Fatture).Corpo.Righe;
        Assert.All(righe, r => Assert.True(r.PrezzoUnitario >= 0));
        Assert.Equal(249m, righe.Sum(x => x.Quantita * x.PrezzoUnitario));
    }

    [Fact]
    public async Task Misto_separa_corso_e_consulenza()
    {
        Pag("cs_3", "c@x.it", TipoPagamento.Misto, 168800, listino: 168800, ore: 1m);
        await Servizio().EmettiPendentiAsync();
        var righe = Assert.Single(_ft.Fatture).Corpo.Righe;
        Assert.Equal(1688m, righe.Sum(x => x.Quantita * x.PrezzoUnitario));
        Assert.Contains(righe, x => x.Descrizione.StartsWith("Consulenza"));
        Assert.Contains(righe, x => x.Descrizione.StartsWith("Corso"));
    }

    [Fact]
    public async Task Ogni_rata_ha_la_sua_fattura_ma_il_cliente_e_creato_una_volta_sola()
    {
        Pag("cs_4", "m@x.it", TipoPagamento.Rate, 9800, rata: 1, rate: 13, pagato: Adesso.AddDays(-1));
        Pag("in_5", "m@x.it", TipoPagamento.Rate, 9800, rata: 2, rate: 13);
        var r = await Servizio().EmettiPendentiAsync();
        Assert.Equal(2, r.Emesse);
        Assert.Equal(2, _ft.Fatture.Count);
        Assert.Equal(1, _ft.ClientiCreati);
        Assert.All(_ft.Fatture, f => Assert.Equal(1, f.Corpo.ClienteId));
        Assert.Contains(_ft.Fatture, f => f.Corpo.Righe[0].Descrizione.EndsWith("rata 2 di 13"));
    }

    [Fact]
    public async Task Con_partita_iva_non_crea_il_cliente_e_la_passa_senza_il_tipo()
    {
        var p = Pag("cs_6", "d@x.it", TipoPagamento.Corso, 99900);
        p.PartitaIva = "eu_vat IT01234567890"; _db.SaveChanges();
        await Servizio().EmettiPendentiAsync();
        Assert.Equal(0, _ft.ClientiCreati);
        Assert.Equal("IT01234567890", Assert.Single(_ft.Fatture).Corpo.PartitaIVA);
    }

    [Fact]
    public async Task Pagamenti_prima_della_data_di_avvio_o_non_pagati_non_si_fatturano()
    {
        Pag("cs_7", "e@x.it", TipoPagamento.Corso, 99900, pagato: new DateTime(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc));
        var inAttesa = Pag("cs_8", "f@x.it", TipoPagamento.Corso, 99900);
        inAttesa.Stato = StatoPagamento.InAttesa; _db.SaveChanges();
        var r = await Servizio().EmettiPendentiAsync();
        Assert.Equal(0, r.Emesse);
        Assert.Empty(_ft.Fatture);
    }

    [Fact]
    public async Task Spento_se_non_configurato()
    {
        Pag("cs_9", "g@x.it", TipoPagamento.Corso, 99900);
        Assert.Equal(0, (await Servizio(configurato: false).EmettiPendentiAsync()).Emesse);
        Assert.Empty(_ft.Fatture);
    }

    [Fact]
    public async Task Fatturazione_giu_il_pagamento_resta_e_la_fattura_parte_al_giro_dopo()
    {
        var p = Pag("cs_10", "h@x.it", TipoPagamento.Corso, 99900);
        _ft.Giu = true;
        var r1 = await Servizio().EmettiPendentiAsync();
        Assert.Equal(1, r1.InErrore);
        var dopoErrore = await _db.Pagamenti.AsNoTracking().SingleAsync(x => x.Id == p.Id);
        Assert.Null(dopoErrore.FatturaId);
        Assert.Equal(1, dopoErrore.FatturaTentativi);
        Assert.False(string.IsNullOrEmpty(dopoErrore.FatturaErrore));

        _ft.Giu = false;
        var r2 = await Servizio().EmettiPendentiAsync();
        Assert.Equal(1, r2.Emesse);
        var ok = await _db.Pagamenti.AsNoTracking().SingleAsync(x => x.Id == p.Id);
        Assert.NotNull(ok.FatturaId);
        Assert.Null(ok.FatturaErrore);
    }

    [Fact]
    public async Task Dopo_troppi_errori_si_ferma_e_segnala_in_admin()
    {
        var p = Pag("cs_11", "i@x.it", TipoPagamento.Corso, 99900);
        _ft.Giu = true;
        for (var i = 0; i < 5; i++) await Servizio().EmettiPendentiAsync();
        var x = await _db.Pagamenti.AsNoTracking().SingleAsync(y => y.Id == p.Id);
        Assert.Equal(3, x.FatturaTentativi);
        Assert.True(x.DaRivedere);
    }

    [Fact]
    public async Task Richiesta_rifiutata_come_non_valida_non_si_riprova()
    {
        var p = Pag("cs_12", "l@x.it", TipoPagamento.Corso, 99900);
        _ft.Rifiuta = true;
        await Servizio().EmettiPendentiAsync();
        await Servizio().EmettiPendentiAsync();
        Assert.Equal(1, _ft.Tentativi);
        Assert.True((await _db.Pagamenti.AsNoTracking().SingleAsync(y => y.Id == p.Id)).DaRivedere);
    }

    [Fact]
    public void Righe_che_non_tornano_diventano_una_riga_sola_dell_importo_pagato()
    {
        var p = Pag("cs_13", "n@x.it", TipoPagamento.Consulenza, 50000, piano: null, listino: 0, sconto: 0, ore: 3m);   // 3 h × 199 = 597 ≠ 500
        var righe = Servizio().CostruisciRighe(p);
        var r = Assert.Single(righe);
        Assert.Equal(500m, r.PrezzoUnitario);
    }

    private sealed class FakeFatturazione : IFatturazioneClient
    {
        public readonly List<(FtCreaFattura Corpo, string Chiave)> Fatture = [];
        public int ClientiCreati, Tentativi;
        public bool Giu, Rifiuta;

        public Task<FtClienteEsito> CreaClienteAsync(FtClienteNuovo c, CancellationToken ct = default)
        {
            if (Giu) throw new FatturazioneException("giù");
            ClientiCreati++; return Task.FromResult(new FtClienteEsito(ClientiCreati, true));
        }

        public Task<FtEsito> CreaFatturaAsync(FtCreaFattura corpo, string chiave, CancellationToken ct = default)
        {
            Tentativi++;
            if (Giu) throw new FatturazioneException("Fatturazione non raggiungibile");
            if (Rifiuta) throw new FatturazioneException("422", 422, definitivo: true);
            Fatture.Add((corpo, chiave));
            return Task.FromResult(new FtEsito(Guid.NewGuid(), $"{30 + Fatture.Count:0000}/2026"));
        }
    }

    private sealed class FakeStripe : IDatiClienteStripe
    {
        public Task<DatiClienteStripe?> LeggiAsync(string r, CancellationToken ct = default)
            => Task.FromResult<DatiClienteStripe?>(new("Mario Rossi", "Via Roma 1", "Milano", "20100", "IT"));
    }

    private sealed class FixedTime(DateTime t) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(t, TimeSpan.Zero);
    }
}
