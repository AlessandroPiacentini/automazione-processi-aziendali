using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using GECO.Corso.Infrastructure.Seeding;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.IntegrationTests.Persistence;

public class SeedTests : IAsyncLifetime
{
    private SqliteConnection _conn = null!;
    private CorsoDbContext _db = null!;

    public async Task InitializeAsync()
    {
        _conn = new SqliteConnection("Data Source=:memory:");
        await _conn.OpenAsync();
        _db = new CorsoDbContext(new DbContextOptionsBuilder<CorsoDbContext>().UseSqlite(_conn).Options);
        await _db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _conn.DisposeAsync();
    }

    [Fact]
    public async Task Seed_crea_10_moduli_e_36_lezioni_tutte_non_pubblicate()
    {
        await CatalogoSeed.SeedAsync(_db);
        Assert.Equal(10, await _db.Moduli.CountAsync());
        Assert.Equal(36, await _db.Lezioni.CountAsync());
        Assert.Equal(0, await _db.Lezioni.CountAsync(l => l.Pubblicata));
    }

    [Fact]
    public async Task Seed_e_idempotente_e_non_sovrascrive_modifiche_admin()
    {
        await CatalogoSeed.SeedAsync(_db);
        var l = await _db.Lezioni.SingleAsync(x => x.Numero == "2.3");
        l.Titolo = "Titolo corretto dall'admin";
        l.Pubblicata = true;
        l.PianoMinimo = Piano.Pro;
        await _db.SaveChangesAsync();

        await CatalogoSeed.SeedAsync(_db);

        Assert.Equal(36, await _db.Lezioni.CountAsync());
        var dopo = await _db.Lezioni.AsNoTracking().SingleAsync(x => x.Numero == "2.3");
        Assert.Equal("Titolo corretto dall'admin", dopo.Titolo);
        Assert.True(dopo.Pubblicata);
        Assert.Equal(Piano.Pro, dopo.PianoMinimo);
    }

    [Theory]
    [InlineData("0.2")]
    [InlineData("2.5")]
    [InlineData("4.4")]
    [InlineData("5.4")]
    [InlineData("6.4")]
    [InlineData("P.4")]
    public async Task Lezioni_tolte_non_sono_nel_catalogo(string numero)
    {
        await CatalogoSeed.SeedAsync(_db);
        Assert.False(await _db.Lezioni.AnyAsync(l => l.Numero == numero));
    }

    [Theory]
    [InlineData("3.1", Piano.Avanzato)]
    [InlineData("3.2", Piano.Base)]
    [InlineData("3.3", Piano.Avanzato)]
    [InlineData("4.1", Piano.Avanzato)]
    [InlineData("4.2", Piano.Base)]
    [InlineData("P.1", Piano.Base)]
    [InlineData("5.1", Piano.Avanzato)]
    [InlineData("6.3", Piano.Avanzato)]
    public async Task Il_piano_e_per_lezione_non_per_modulo(string numero, Piano atteso)
    {
        await CatalogoSeed.SeedAsync(_db);
        Assert.Equal(atteso, (await _db.Lezioni.SingleAsync(l => l.Numero == numero)).PianoMinimo);
    }

    [Fact]
    public async Task Il_modulo_V_Vendita_avanzata_sta_tra_Consulenza_e_Tecnico_avanzato_con_4_bozze_Avanzato()
    {
        await CatalogoSeed.SeedAsync(_db);
        var ordine = (await _db.Moduli.AsNoTracking().OrderBy(m => m.Ordine).Select(m => m.Codice).ToListAsync());
        Assert.Equal(["0", "W", "1", "2", "3", "4", "P", "5", "V", "6"], ordine);

        var v = await _db.Lezioni.AsNoTracking().Include(l => l.Modulo).Where(l => l.Modulo!.Codice == "V").OrderBy(l => l.Ordine).ToListAsync();
        Assert.Equal(["V.1", "V.2", "V.3", "V.4"], v.Select(l => l.Numero));
        Assert.Equal(["Offerta e prezzo a valore", "Obiezioni e trattativa", "Proposta scritta e chiusura", "Da un cliente a dieci"], v.Select(l => l.Titolo));
        Assert.All(v, l => { Assert.Equal(Piano.Avanzato, l.PianoMinimo); Assert.False(l.Pubblicata); Assert.Equal(l.Numero, l.Cartella); });
    }

    [Fact]
    public async Task Un_database_esistente_riceve_il_modulo_V_tra_5_e_6_senza_cambiare_l_ordine_degli_altri()
    {
        await CatalogoSeed.SeedAsync(_db);
        // stato di prima: niente V, ordine scelto dall'admin (2 prima di 1)
        var v = await _db.Moduli.SingleAsync(m => m.Codice == "V");
        _db.Lezioni.RemoveRange(_db.Lezioni.Where(l => l.ModuloId == v.Id));
        _db.Moduli.Remove(v);
        await _db.SaveChangesAsync();
        var m1 = await _db.Moduli.SingleAsync(m => m.Codice == "1"); var m2 = await _db.Moduli.SingleAsync(m => m.Codice == "2");
        (m1.Ordine, m2.Ordine) = (m2.Ordine, m1.Ordine);
        foreach (var m in _db.Moduli.Where(m => m.Ordine > 7).ToList()) m.Ordine = m.Ordine;   // 6 resta ultimo
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await CatalogoSeed.SeedAsync(_db);

        var ordine = await _db.Moduli.AsNoTracking().OrderBy(m => m.Ordine).Select(m => m.Codice).ToListAsync();
        Assert.Equal(["0", "W", "2", "1", "3", "4", "P", "5", "V", "6"], ordine);
        Assert.Equal(10, (await _db.Moduli.AsNoTracking().Select(m => m.Ordine).Distinct().ToListAsync()).Count);   // nessun ordine doppio
    }

    [Fact]
    public async Task Il_catalogo_non_contiene_piu_le_lezioni_tolte_e_ha_la_3_2_con_il_titolo_giusto()
    {
        await CatalogoSeed.SeedAsync(_db);
        Assert.False(await _db.Lezioni.AnyAsync(l => l.Numero == "4.5" || l.Numero == "5.3" || l.Numero == "5.4"));
        Assert.True(await _db.Lezioni.AnyAsync(l => l.Numero == "4.3"));                      // rimandata: resta come bozza
        Assert.Equal("Il chatbot chiede a Giulia su Telegram", (await _db.Lezioni.SingleAsync(l => l.Numero == "3.2")).Titolo);
    }

    [Theory]
    [InlineData("3.1")] [InlineData("3.3")] [InlineData("3.4")] [InlineData("4.1")]
    public async Task Le_lezioni_3_1_3_3_3_4_e_4_1_sono_del_piano_Avanzato(string numero)
    {
        await CatalogoSeed.SeedAsync(_db);
        Assert.Equal(Piano.Avanzato, (await _db.Lezioni.SingleAsync(l => l.Numero == numero)).PianoMinimo);
    }
}
