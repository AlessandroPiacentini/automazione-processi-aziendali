using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

public class QuotaCedibileCalculatorTests
{
    private static readonly QuotaCedibileCalculator Calculator = new();

    private static QuotaCedibileRequest Request(
        decimal nettoMensile,
        int durataMesi = 24,
        decimal tassoAnnuoNominale = 0m,
        decimal tfrMaturato = 0m,
        decimal cessioniODelegheInCorso = 0m,
        Platea platea = Platea.DipendentePrivato) =>
        new(nettoMensile, durataMesi, tassoAnnuoNominale, tfrMaturato, cessioniODelegheInCorso, platea);

    [Fact]
    public void Rata_massima_e_20_percento_del_netto()
    {
        var result = Calculator.Calcola(Request(1_600m, tfrMaturato: 10_000m));

        Assert.Equal(320.00m, result.RataMassima);
    }

    [Theory]
    [InlineData(1_000, 200)]
    [InlineData(2_000, 400)]
    [InlineData(2_500, 500)]
    [InlineData(3_200, 640)]
    public void Rata_massima_e_sempre_un_quinto_del_netto(decimal netto, decimal rataAttesa)
    {
        var result = Calculator.Calcola(Request(netto, platea: Platea.DipendentePubblicoNoiPA));

        Assert.Equal(rataAttesa, result.RataMassima);
    }

    [Fact]
    public void Cumulo_gia_al_limite_blocca_la_nuova_quota()
    {
        var result = Calculator.Calcola(Request(
            nettoMensile: 1_000m,
            cessioniODelegheInCorso: 400m)); // limite cumulo (40% di default, Tappa B gruppo 1) = 400 → già saturo

        Assert.Equal(0m, result.QuotaResidua);
        Assert.Equal(0m, result.ImportoErogabileStimato);
        // Punto Policy Cliente, Tappa B gruppo 1: il
        // testo non nomina più "2/5"/"40%" come una frazione fissa (fix di onestà — leggeva come tetto
        // di legge per adiacenza col vero 1/5 della rata massima) — verifica solo che citi il concetto
        // "limite di cumulo", non il valore letterale, che ora è configurabile.
        Assert.Contains(result.Motivazioni, m => m.Contains("limite di cumulo"));
    }

    /// <summary>
    /// Punto Policy Cliente, Tappa B gruppo 1: prova
    /// diretta che <see cref="QuotaCedibileOptions.LimiteCumuloRelativo"/> è davvero letto dal calcolo
    /// (non un binding silenzioso mai esercitato) — due calcolatori con solo quel valore diverso
    /// producono limiti di cumulo diversi sullo stesso input.
    /// </summary>
    [Fact]
    public void LimiteCumuloRelativo_diverso_dal_default_cambia_la_capacita_residua()
    {
        var calcolatoreDefault = new QuotaCedibileCalculator();
        var calcolatorePersonalizzato = new QuotaCedibileCalculator(new QuotaCedibileOptions { LimiteCumuloRelativo = 0.30m });
        var richiesta = Request(nettoMensile: 1_000m, cessioniODelegheInCorso: 350m);

        var risultatoDefault = calcolatoreDefault.Calcola(richiesta);
        var risultatoPersonalizzato = calcolatorePersonalizzato.Calcola(richiesta);

        // Default (40%): limite 400, residuo capacità 50 sotto il cumulo -> quota residua > 0.
        // Personalizzato (30%): limite 300, già sotto le 350 impegnate -> quota residua 0.
        Assert.True(risultatoDefault.QuotaResidua > 0m);
        Assert.Equal(0m, risultatoPersonalizzato.QuotaResidua);
    }

    [Fact]
    public void Cumulo_parziale_riduce_la_quota_residua_sotto_la_rata_massima()
    {
        var result = Calculator.Calcola(Request(
            nettoMensile: 1_000m,
            cessioniODelegheInCorso: 250m)); // limite cumulo 400 - 250 = 150 < rata massima 200

        Assert.Equal(200.00m, result.RataMassima);
        Assert.Equal(150.00m, result.QuotaResidua);
    }

    [Fact]
    public void Doppio_quinto_statale_la_quota_residua_resta_entro_il_cumulo_40_percento()
    {
        var result = Calculator.Calcola(Request(
            nettoMensile: 2_000m,
            cessioniODelegheInCorso: 450m, // CQS già attiva
            platea: Platea.DipendentePubblicoNoiPA));

        Assert.Equal(400.00m, result.RataMassima);
        // limite cumulo 800 - 450 già impegnati = 350, sotto la rata massima di 400
        Assert.Equal(350.00m, result.QuotaResidua);
    }

    [Fact]
    public void Tfr_insufficiente_riduce_proporzionalmente_erogabile_per_dipendente_privato()
    {
        // netto 1.600 → rata 320; tasso 0 e durata 24 → erogabile ante taglio = 320*24 = 7.680
        // soglia TFR default 2.500; TFR maturato 1.250 → fattore 0.5
        var result = Calculator.Calcola(Request(
            nettoMensile: 1_600m,
            durataMesi: 24,
            tfrMaturato: 1_250m,
            platea: Platea.DipendentePrivato));

        Assert.True(result.VincoloTfrAttivo);
        Assert.Equal(-1_250.00m, result.TfrMinimoResiduo);
        Assert.Equal(3_840.00m, result.ImportoErogabileStimato); // 7.680 * 0.5
    }

    [Fact]
    public void Tfr_azzerato_blocca_completamente_erogabile()
    {
        var result = Calculator.Calcola(Request(
            nettoMensile: 1_600m,
            durataMesi: 24,
            tfrMaturato: 0m,
            platea: Platea.DipendentePrivato));

        Assert.True(result.VincoloTfrAttivo);
        Assert.Equal(0m, result.ImportoErogabileStimato);
    }

    [Fact]
    public void Vincolo_tfr_non_si_applica_ai_dipendenti_pubblici_noipa()
    {
        // garanzia accessoria dei pubblici è la stabilità del rapporto, non il TFR (§2 documento sorgente)
        var result = Calculator.Calcola(Request(
            nettoMensile: 1_600m,
            durataMesi: 24,
            tfrMaturato: 0m,
            platea: Platea.DipendentePubblicoNoiPA));

        Assert.False(result.VincoloTfrAttivo);
        Assert.Null(result.TfrMinimoResiduo);
        Assert.Equal(7_680.00m, result.ImportoErogabileStimato); // 320 * 24, nessun taglio
    }

    [Fact]
    public void Vincolo_tfr_non_si_applica_ai_pensionati()
    {
        var result = Calculator.Calcola(Request(
            nettoMensile: 700m,
            durataMesi: 10,
            tfrMaturato: 0m,
            platea: Platea.PensionatoInps));

        Assert.False(result.VincoloTfrAttivo);
        Assert.Null(result.TfrMinimoResiduo);
    }

    [Fact]
    public void Quota_minima_vitale_pensionato_taglia_la_quota_residua()
    {
        // netto 600 → rata 120 → residuo netto dopo rata 480 < quota minima vitale default 550
        // nuova quota residua = 600 - 550 = 50
        var result = Calculator.Calcola(Request(
            nettoMensile: 600m,
            durataMesi: 10,
            platea: Platea.PensionatoInps));

        Assert.Equal(120.00m, result.RataMassima);
        Assert.Equal(50.00m, result.QuotaResidua);
        Assert.Equal(500.00m, result.ImportoErogabileStimato); // 50 * 10, tasso 0
        Assert.Contains(result.Motivazioni, m => m.Contains("quota minima vitale"));
    }

    [Fact]
    public void Quota_minima_vitale_non_scatta_quando_il_residuo_e_sufficiente()
    {
        var result = Calculator.Calcola(Request(
            nettoMensile: 2_000m,
            durataMesi: 10,
            platea: Platea.PensionatoInps));

        Assert.Equal(400.00m, result.RataMassima);
        Assert.Equal(400.00m, result.QuotaResidua); // nessun taglio: 2.000 - 400 = 1.600 >> 550
        Assert.DoesNotContain(result.Motivazioni, m => m.Contains("quota minima vitale"));
    }

    // Ordine di lavoro (2-3 settembre 2026): due difetti reali trovati verificando 289-pensionato-
    // doppio-quinto-aporti e il corpus 02-quota-satura/03-quota-vitale, non ipotizzati — costruito un
    // caso, osservato cosa usciva davvero, poi confermato sui 5 fascicoli pensionato reali del corpus
    // (ground truth, zero LLM) prima di correggere.

    /// <summary>
    /// Blocco A — il limite di cumulo per il pensionato INPS non è la prassi del 40% (pensata per
    /// privato/pubblico, dove cessione e delega si cumulano): è un vincolo di dominio, coincide col
    /// tetto della singola cessione. Prima della correzione questo identico input produceva
    /// RataMassima=200,00 e QuotaResidua=200,00 — un secondo quinto pieno concesso a un pensionato con
    /// una cessione già al quinto pieno, che per l'INPS non può esistere (nessuna delega ammessa, una
    /// seconda cessione richiede l'estinzione della prima).
    /// </summary>
    [Fact]
    public void Pensionato_con_cessione_gia_al_quinto_pieno_non_riceve_un_secondo_quinto()
    {
        var result = Calculator.Calcola(Request(
            nettoMensile: 1_000m,
            cessioniODelegheInCorso: 200m, // esattamente 1/5 di 1.000
            platea: Platea.PensionatoInps));

        Assert.Equal(200.00m, result.RataMassima);
        Assert.Equal(0m, result.QuotaResidua);
        Assert.Contains(result.Motivazioni, m => m.Contains("delega") && m.Contains("non è ammessa"));
    }

    [Fact]
    public void Pensionato_con_cessione_sotto_il_quinto_pieno_riceve_solo_la_capacita_residua()
    {
        // Cessione già in corso a metà di un quinto pieno: la capacità residua sotto il vincolo di
        // dominio (un quinto) è la differenza, non il 40% meno la cessione.
        var result = Calculator.Calcola(Request(
            nettoMensile: 1_000m,
            cessioniODelegheInCorso: 100m, // metà di un quinto pieno (200)
            platea: Platea.PensionatoInps));

        Assert.Equal(200.00m, result.RataMassima);
        Assert.Equal(100.00m, result.QuotaResidua); // 200 (tetto di dominio) - 100 già impegnati
    }

    /// <summary>
    /// Blocco B — verificato sui documenti reali (identità ImportoLordoMensile − RitenuteIrpef =
    /// NettoMensile, esatta su 3 fascicoli del corpus, CessioniODelegheInCorso mai coinvolta): il
    /// NettoMensile di un cedolino pensione NON è già al netto di una cessione/delega già in corso —
    /// il residuo realmente in tasca al pensionato, per il vincolo di quota minima vitale, è
    /// NettoMensile meno quanto già trattenuto per cessioni in corso, non NettoMensile da solo.
    /// </summary>
    [Fact]
    public void Quota_minima_vitale_pensionato_considera_anche_le_cessioni_gia_in_corso()
    {
        // 290-pensionato-quota-vitale-tomasini (corpus reale): netto 686,35, cessione già in corso
        // 57,63 (< un quinto pieno, quindi il vincolo di cumulo di dominio da solo non azzera la
        // quota) — il residuo realmente in tasca dopo una nuova rata di 79,64 sarebbe 686,35 - 57,63 -
        // 79,64 = 549,08, sotto la soglia di 550: il taglio deve scattare, non ignorare la cessione già
        // in corso.
        var result = Calculator.Calcola(Request(
            nettoMensile: 686.35m,
            durataMesi: 10,
            cessioniODelegheInCorso: 57.63m,
            platea: Platea.PensionatoInps));

        Assert.Equal(137.27m, result.RataMassima);
        Assert.Equal(78.72m, result.QuotaResidua); // 686,35 - 57,63 - 550, non 686,35 - 550
        Assert.Contains(result.Motivazioni, m => m.Contains("quota minima vitale"));
    }

    [Fact]
    public void Quota_minima_vitale_pensionato_senza_cessioni_in_corso_resta_invariata()
    {
        // 306-pensionato-quota-vitale-gianinazzi (corpus reale): nessuna cessione già in corso — la
        // correzione non deve cambiare nulla quando non c'è nulla da sottrarre.
        var result = Calculator.Calcola(Request(
            nettoMensile: 633.46m,
            durataMesi: 10,
            cessioniODelegheInCorso: 0m,
            platea: Platea.PensionatoInps));

        Assert.Equal(126.69m, result.RataMassima);
        Assert.Equal(83.46m, result.QuotaResidua);
        Assert.Contains(result.Motivazioni, m => m.Contains("quota minima vitale"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(121)]
    [InlineData(-5)]
    public void Durata_fuori_dal_range_lancia_errore_di_dominio(int durataMesi)
    {
        Assert.Throws<CqsDomainException>(() => Calculator.Calcola(Request(1_600m, durataMesi: durataMesi)));
    }

    [Fact]
    public void Durata_al_limite_di_120_mesi_e_valida()
    {
        var result = Calculator.Calcola(Request(1_600m, durataMesi: 120, tfrMaturato: 10_000m));

        Assert.Equal(320.00m, result.RataMassima);
    }

    [Fact]
    public void Erogabile_piu_alto_con_tasso_piu_basso_a_parita_di_rata_e_durata()
    {
        var bassoTasso = Calculator.Calcola(Request(1_600m, durataMesi: 120, tassoAnnuoNominale: 0.06m, platea: Platea.DipendentePubblicoNoiPA));
        var altoTasso = Calculator.Calcola(Request(1_600m, durataMesi: 120, tassoAnnuoNominale: 0.12m, platea: Platea.DipendentePubblicoNoiPA));

        Assert.True(bassoTasso.ImportoErogabileStimato > altoTasso.ImportoErogabileStimato);
    }

    [Fact]
    public void Esempio_del_documento_sorgente_netto_1600_rata_320_120_mesi_erogabile_indicativo_tra_20000_e_28000()
    {
        // §4 del documento sorgente: "netto 1.600 € → rata 320 € → 120 mesi → importo indicativo
        // 20.000–28.000 € secondo il tasso". Verifica diretta contro l'esempio della fonte.
        var result = Calculator.Calcola(Request(
            nettoMensile: 1_600m,
            durataMesi: 120,
            tassoAnnuoNominale: 0.08m,
            tfrMaturato: 10_000m, // TFR ampio: isola l'effetto del solo tasso/durata
            platea: Platea.DipendentePrivato));

        Assert.Equal(320.00m, result.RataMassima);
        Assert.InRange(result.ImportoErogabileStimato, 20_000.00m, 28_000.00m);
    }

    [Fact]
    public void Passaggi_del_calcolo_sono_sempre_tracciati()
    {
        var result = Calculator.Calcola(Request(1_600m, tfrMaturato: 10_000m));

        Assert.NotEmpty(result.Passaggi);
        Assert.Contains(result.Passaggi, p => p.Nome.Contains("Rata massima"));
    }
}
