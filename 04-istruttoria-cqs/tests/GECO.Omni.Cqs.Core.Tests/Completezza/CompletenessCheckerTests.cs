using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

public class CompletenessCheckerTests
{
    private static readonly CompletenessChecker Checker = new();

    private static DocumentoPratica Doc(TipoDocumento tipo, string id) => new(id, tipo, $"{id}.pdf", "pdf", []);

    private static Pratica PraticaCon(Platea platea, params TipoDocumento[] tipiPresenti)
    {
        var documenti = tipiPresenti
            .Select((tipo, i) => Doc(tipo, $"doc-{i}"))
            .ToList();
        return new Pratica("pratica-1", "tenant-1", platea, documenti);
    }

    // R5 Parte B: i 4 documenti "a valle" (EstrattoConto, Secci, AttoCessioneBenestare,
    // PolizzaVitaImpiego) sono ora richiesti per tutte le platee — duplicati qui in ogni fixture
    // "completo" per lo stesso motivo per cui compaiono duplicati nella checklist di produzione: un
    // dato costante piccolo, ripetuto per chiarezza, non un elenco condiviso che complicherebbe la
    // lettura del singolo test.
    private static readonly TipoDocumento[] DocumentiAValle =
    [
        TipoDocumento.EstrattoConto,
        TipoDocumento.Secci,
        TipoDocumento.AttoCessioneBenestare,
        TipoDocumento.PolizzaVitaImpiego,
    ];

    [Fact]
    public void Privato_completo_con_tutti_i_documenti_obbligatori()
    {
        var pratica = PraticaCon(
            Platea.DipendentePrivato,
            [
                TipoDocumento.DocumentoIdentita,
                TipoDocumento.CodiceFiscale,
                TipoDocumento.BustaPaga,
                TipoDocumento.CertificazioneUnica,
                TipoDocumento.CertificatoStipendioQuotaCedibile,
                .. DocumentiAValle,
            ]);

        var result = Checker.Verifica(pratica);

        Assert.True(result.Completa);
        Assert.Empty(result.Mancanti);
        Assert.Equal(string.Empty, result.RichiestaIntegrazioneTesto);
    }

    [Fact]
    public void Privato_con_busta_paga_mancante_genera_richiesta_integrazione()
    {
        var pratica = PraticaCon(
            Platea.DipendentePrivato,
            [
                TipoDocumento.DocumentoIdentita,
                TipoDocumento.CodiceFiscale,
                TipoDocumento.CertificazioneUnica,
                TipoDocumento.CertificatoStipendioQuotaCedibile,
                .. DocumentiAValle,
            ]);

        var result = Checker.Verifica(pratica);

        Assert.False(result.Completa);
        Assert.Equal([TipoDocumento.BustaPaga], result.Mancanti);
        Assert.Contains("pratica-1", result.RichiestaIntegrazioneTesto);
        Assert.Contains("busta paga", result.RichiestaIntegrazioneTesto);
    }

    [Fact]
    public void Pubblico_noipa_completo_con_tutti_i_documenti_obbligatori()
    {
        var pratica = PraticaCon(
            Platea.DipendentePubblicoNoiPA,
            [
                TipoDocumento.DocumentoIdentita,
                TipoDocumento.CodiceFiscale,
                TipoDocumento.AllegatoB1Noipa,
                TipoDocumento.CertificazioneUnica,
                .. DocumentiAValle,
            ]);

        var result = Checker.Verifica(pratica);

        Assert.True(result.Completa);
        Assert.Empty(result.Mancanti);
        Assert.Equal(string.Empty, result.RichiestaIntegrazioneTesto);
    }

    [Fact]
    public void Pubblico_noipa_con_allegato_b1_mancante_genera_richiesta_integrazione()
    {
        var pratica = PraticaCon(
            Platea.DipendentePubblicoNoiPA,
            [
                TipoDocumento.DocumentoIdentita,
                TipoDocumento.CodiceFiscale,
                TipoDocumento.CertificazioneUnica,
                .. DocumentiAValle,
            ]);

        var result = Checker.Verifica(pratica);

        Assert.False(result.Completa);
        Assert.Equal([TipoDocumento.AllegatoB1Noipa], result.Mancanti);
        Assert.Contains("Allegato B1 NoiPA", result.RichiestaIntegrazioneTesto);
    }

    [Fact]
    public void Pensionato_completo_con_tutti_i_documenti_obbligatori()
    {
        var pratica = PraticaCon(
            Platea.PensionatoInps,
            [
                TipoDocumento.DocumentoIdentita,
                TipoDocumento.CodiceFiscale,
                TipoDocumento.ObisM,
                TipoDocumento.ComunicazioneCedibilitaInps,
                TipoDocumento.CertificazioneUnica,
                .. DocumentiAValle,
            ]);

        var result = Checker.Verifica(pratica);

        Assert.True(result.Completa);
        Assert.Empty(result.Mancanti);
        Assert.Equal(string.Empty, result.RichiestaIntegrazioneTesto);
    }

    [Fact]
    public void Pensionato_con_obis_m_mancante_genera_richiesta_integrazione()
    {
        var pratica = PraticaCon(
            Platea.PensionatoInps,
            [
                TipoDocumento.DocumentoIdentita,
                TipoDocumento.CodiceFiscale,
                TipoDocumento.ComunicazioneCedibilitaInps,
                TipoDocumento.CertificazioneUnica,
                .. DocumentiAValle,
            ]);

        var result = Checker.Verifica(pratica);

        Assert.False(result.Completa);
        Assert.Equal([TipoDocumento.ObisM], result.Mancanti);
        Assert.Contains("OBIS/M", result.RichiestaIntegrazioneTesto);
    }

    [Fact]
    public void Pensionato_con_cu_mancante_genera_richiesta_integrazione()
    {
        // R5 Parte B: caso "doc-mancante" del corpus realistico — manca solo la CU, tutto il resto
        // presente (inclusi i documenti a valle).
        var pratica = PraticaCon(
            Platea.PensionatoInps,
            [
                TipoDocumento.DocumentoIdentita,
                TipoDocumento.CodiceFiscale,
                TipoDocumento.ObisM,
                TipoDocumento.ComunicazioneCedibilitaInps,
                .. DocumentiAValle,
            ]);

        var result = Checker.Verifica(pratica);

        Assert.False(result.Completa);
        Assert.Equal([TipoDocumento.CertificazioneUnica], result.Mancanti);
        Assert.Contains("Certificazione Unica (CU)", result.RichiestaIntegrazioneTesto);
    }

    [Fact]
    public void Privato_con_documento_a_valle_mancante_genera_richiesta_integrazione()
    {
        var pratica = PraticaCon(
            Platea.DipendentePrivato,
            [
                TipoDocumento.DocumentoIdentita,
                TipoDocumento.CodiceFiscale,
                TipoDocumento.BustaPaga,
                TipoDocumento.CertificazioneUnica,
                TipoDocumento.CertificatoStipendioQuotaCedibile,
                TipoDocumento.EstrattoConto,
                TipoDocumento.Secci,
                TipoDocumento.AttoCessioneBenestare,
                // PolizzaVitaImpiego mancante
            ]);

        var result = Checker.Verifica(pratica);

        Assert.False(result.Completa);
        Assert.Equal([TipoDocumento.PolizzaVitaImpiego], result.Mancanti);
        Assert.Contains("polizza vita e impiego", result.RichiestaIntegrazioneTesto);
    }

    [Fact]
    public void Pratica_senza_documenti_segnala_tutti_i_mancanti_della_platea()
    {
        var pratica = new Pratica("pratica-vuota", "tenant-1", Platea.PensionatoInps, []);

        var result = Checker.Verifica(pratica);

        Assert.False(result.Completa);
        Assert.Equal(9, result.Mancanti.Count);
    }
}
