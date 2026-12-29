using GECO.Corso.Domain.Enums;
using GECO.Corso.Web.Billing;

namespace GECO.Corso.IntegrationTests.Billing;

/// <summary>Calcolo della differenza di prezzo e formato delle cifre: sono i punti dove un errore costa soldi.</summary>
public class ListinoTests
{
    private static Listino Eur() => new(new Dictionary<Piano, PrezzoPiano>
    {
        [Piano.Base] = new(99900, "eur"), [Piano.Avanzato] = new(149900, "eur"), [Piano.Pro] = new(199900, "EUR"),
    });

    [Theory]
    [InlineData(Piano.Base, Piano.Avanzato, 50000)]
    [InlineData(Piano.Avanzato, Piano.Pro, 50000)]
    [InlineData(Piano.Base, Piano.Pro, 100000)]
    public void La_differenza_e_il_prezzo_alto_meno_quello_basso(Piano da, Piano a, long atteso)
        => Assert.Equal(atteso, Eur().Differenza(da, a)!.Centesimi);

    [Theory]
    [InlineData(Piano.Base, Piano.Base)]
    [InlineData(Piano.Avanzato, Piano.Base)]
    [InlineData(Piano.Pro, Piano.Avanzato)]
    public void Verso_lo_stesso_piano_o_uno_inferiore_non_c_e_differenza(Piano da, Piano a)
        => Assert.Null(Eur().Differenza(da, a));

    [Fact]
    public void Se_manca_un_prezzo_o_le_valute_non_coincidono_non_si_inventa_nulla()
    {
        var senzaPro = new Listino(new Dictionary<Piano, PrezzoPiano> { [Piano.Base] = new(99900, "eur"), [Piano.Avanzato] = new(149900, "eur") });
        Assert.Null(senzaPro.Differenza(Piano.Base, Piano.Pro));

        var miste = new Listino(new Dictionary<Piano, PrezzoPiano> { [Piano.Base] = new(99900, "eur"), [Piano.Avanzato] = new(149900, "chf") });
        Assert.Null(miste.Differenza(Piano.Base, Piano.Avanzato));
    }

    [Fact]
    public void Un_prezzo_di_passaggio_non_positivo_viene_rifiutato()
    {
        var invertito = new Listino(new Dictionary<Piano, PrezzoPiano> { [Piano.Base] = new(149900, "eur"), [Piano.Avanzato] = new(99900, "eur") });
        Assert.Null(invertito.Differenza(Piano.Base, Piano.Avanzato));
    }

    [Theory]
    [InlineData(99900, "eur", "999 €")]
    [InlineData(149900, "eur", "1.499 €")]
    [InlineData(50000, "EUR", "500 €")]
    [InlineData(49950, "eur", "499,50 €")]
    [InlineData(149900, "chf", "CHF 1.499")]
    public void Le_cifre_si_scrivono_all_italiana(long centesimi, string valuta, string atteso)
        => Assert.Equal(atteso, Listino.Formatta(new PrezzoPiano(centesimi, valuta)).Replace(' ', ' '));

    [Theory]
    [InlineData("base", true, Piano.Base)]
    [InlineData("Avanzato", true, Piano.Avanzato)]
    [InlineData(" PRO ", true, Piano.Pro)]
    [InlineData("platino", false, default(Piano))]
    [InlineData("", false, default(Piano))]
    [InlineData(null, false, default(Piano))]
    [InlineData("0", false, default(Piano))]
    [InlineData("1", false, default(Piano))]
    public void Il_nome_del_piano_nell_indirizzo_si_legge_solo_se_e_uno_dei_tre(string? slug, bool ok, Piano atteso)
    {
        Assert.Equal(ok, PianoSlug.TryParse(slug, out var p));
        if (ok) Assert.Equal(atteso, p);
    }
}
