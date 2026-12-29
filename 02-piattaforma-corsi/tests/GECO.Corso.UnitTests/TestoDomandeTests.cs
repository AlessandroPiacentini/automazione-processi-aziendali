using GECO.Corso.Domain;

namespace GECO.Corso.UnitTests;

public class TestoDomandeTests
{
    [Fact]
    public void Si_legge_e_si_riscrive_senza_perdere_nulla()
    {
        var testo = "? Prima?\r\n- a\r\n+ b\r\n> perché b\r\n\r\n? Seconda?\r\n+ c\r\n- d";
        var (domande, errore) = TestoDomande.Leggi(testo, Guid.NewGuid());
        Assert.Null(errore);
        Assert.Equal((2, 1, 0, "perché b"), (domande.Count, domande[0].Corretta, domande[1].Corretta, domande[0].Spiegazione));
        Assert.Equal(testo.ReplaceLineEndings(), TestoDomande.Scrivi(domande).ReplaceLineEndings());
    }

    [Theory]
    [InlineData("- senza domanda")]
    [InlineData("? Una sola risposta\n+ a")]
    [InlineData("? Nessuna giusta\n- a\n- b")]
    [InlineData("? Due giuste\n+ a\n+ b")]
    [InlineData("testo libero")]
    public void Un_testo_sbagliato_non_produce_domande(string testo)
    {
        var (domande, errore) = TestoDomande.Leggi(testo, Guid.NewGuid());
        Assert.NotNull(errore);
        Assert.Empty(domande);
    }

    [Fact]
    public void Vuoto_significa_nessun_test() => Assert.Equal((0, null), (TestoDomande.Leggi("  \n", Guid.NewGuid()).Domande.Count, TestoDomande.Leggi("", Guid.NewGuid()).Errore));
}
