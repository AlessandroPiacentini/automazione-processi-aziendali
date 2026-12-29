using GECO.Omni.Cqs.Core;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

/// <summary>
/// Tappa 2, Decisione 1: <c>NettoMensileCertificato</c>
/// (AL LORDO delle cessioni già in corso) deve avere priorità su <c>NettoMensile</c> (BustaPaga, netto
/// GIÀ decurtato) quando entrambi sono presenti nell'input — altrimenti il calcolo sottrae la stessa
/// cessione due volte (una nel netto già decurtato, una in <c>CessioniODelegheInCorso</c>).
/// </summary>
public class QuotaCedibileCalcoloDominioTests
{
    private static readonly QuotaCedibileCalcoloDominio Dominio = new(new QuotaCedibileCalculator());

    private static readonly Dictionary<string, object?> ParametriPrivato = new() { ["variante"] = "dipendente-privato" };

    [Fact]
    public void Preferisce_NettoMensileCertificato_quando_presente()
    {
        // NettoMensileCertificato (AL LORDO) = 1500, CessioniODelegheInCorso = 100 -> NettoMensile
        // (BustaPaga, GIÀ decurtato) coerente sarebbe 1400. Se il calcolo usasse per errore 1400 invece
        // di 1500, RataMassima risulterebbe 280.00 invece di 300.00: la differenza di 20 esiste proprio
        // per far fallire rumorosamente un futuro regresso a "usa sempre NettoMensile".
        var input = new Dictionary<string, decimal?>
        {
            ["NettoMensile"] = 1_400m,
            ["NettoMensileCertificato"] = 1_500m,
            ["CessioniODelegheInCorso"] = 100m,
            ["TfrMaturato"] = 3_000m, // sopra SogliaTfrMinimo di default: irrilevante per RataMassima, serve solo a non far scattare il rifiuto "TFR mancante" (Blocco A)
        };

        var risultato = Dominio.Esegui(input, ParametriPrivato);

        Assert.Equal(300.00m, risultato.Uscite["RataMassima"]);
    }

    [Fact]
    public void Usa_NettoMensile_quando_NettoMensileCertificato_assente()
    {
        // Pensionato/pubblico: nessun documento distingue "al lordo"/"già decurtato" — NettoMensile
        // resta l'unico input, invariato.
        var input = new Dictionary<string, decimal?>
        {
            ["NettoMensile"] = 1_000m,
        };

        var risultato = Dominio.Esegui(input, new Dictionary<string, object?> { ["variante"] = "pensionato-inps" });

        Assert.Equal(200.00m, risultato.Uscite["RataMassima"]);
    }

    /// <summary>
    /// Punto Policy Cliente, Tappa B gruppo 1: prova
    /// che il binding fra <c>parametri["limite_cumulo_relativo"]</c> (baked da DefinizioneLoader da una
    /// policy cliente, vedi PolicyClienteTests) e <see cref="QuotaCedibileOptions.LimiteCumuloRelativo"/>
    /// è REALE — cambiare quel valore in 'parametri' cambia davvero il risultato del wrapper, non un
    /// default che non scatta mai (lo stesso difetto di classe di 'QuotaCedibileOptions mai collegata',
    /// verificato qui invece che assunto).
    /// </summary>
    [Fact]
    public void LimiteCumuloRelativo_in_parametri_cambia_davvero_il_risultato_del_wrapper()
    {
        // NettoMensileCertificato (non NettoMensile): questa prova verifica SOLO il binding della
        // policy, non la correzione D8 (F3.8) sotto — usare NettoMensile (BustaPaga, già netto di
        // cessioni) qui avrebbe fatto scattare anche l'aggiustamento D8, mescolando due prove diverse
        // nello stesso fixture. NettoMensileCertificato è già AL LORDO per costruzione, nessun
        // aggiustamento si applica: gli stessi numeri di sempre.
        var input = new Dictionary<string, decimal?>
        {
            ["NettoMensileCertificato"] = 1_000m,
            ["CessioniODelegheInCorso"] = 350m,
            ["TfrMaturato"] = 3_000m, // sopra SogliaTfrMinimo di default: irrilevante per QuotaResidua, serve solo a non far scattare il rifiuto "TFR mancante" (Blocco A)
        };

        var risultatoDefault = Dominio.Esegui(input, ParametriPrivato);

        var parametriConPolicy = new Dictionary<string, object?>(ParametriPrivato) { ["limite_cumulo_relativo"] = 0.30m };
        var risultatoConPolicy = Dominio.Esegui(input, parametriConPolicy);

        // Default (40%, nessuna policy in parametri): limite 400, capacità residua 50 -> quota residua > 0.
        // Con policy (30% in parametri): limite 300, già sotto le 350 impegnate -> quota residua 0.
        Assert.True(risultatoDefault.Uscite["QuotaResidua"] > 0m);
        Assert.Equal(0m, risultatoConPolicy.Uscite["QuotaResidua"]);
    }

    // Blocco A (ordine di lavoro CQS, 1 settembre 2026): IL DIFETTO PIÙ GRAVE trovato stanotte — un
    // NettoMensile assente veniva trattato come 0, producendo "Cumulo cessioni/deleghe già al limite
    // del 2/5" per un motivo mai vero (era un input mancante, non un cumulo esaurito). Prova diretta
    // che ora si rifiuta esplicitamente, mai un'aritmetica su uno zero implicito.

    [Fact]
    public void NettoMensile_assente_rifiuta_il_calcolo_invece_di_assumerlo_zero()
    {
        var input = new Dictionary<string, decimal?> { ["CessioniODelegheInCorso"] = 0m };

        var risultato = Dominio.Esegui(input, ParametriPrivato);

        Assert.Empty(risultato.Uscite);
        Assert.NotNull(risultato.Motivo);
        Assert.Contains("reddito netto mensile", risultato.Motivo, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cumulo", risultato.Motivo, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TfrMaturato_assente_su_dipendente_privato_rifiuta_il_calcolo()
    {
        var input = new Dictionary<string, decimal?> { ["NettoMensile"] = 1_500m };

        var risultato = Dominio.Esegui(input, ParametriPrivato);

        Assert.Empty(risultato.Uscite);
        Assert.NotNull(risultato.Motivo);
        Assert.Contains("TFR maturato", risultato.Motivo);
    }

    [Fact]
    public void TfrMaturato_assente_su_pensionato_non_blocca_il_calcolo()
    {
        // Il vincolo TFR si applica solo al dipendente privato — un pensionato senza TfrMaturato non
        // deve mai essere rifiutato per un dato che non lo riguarda.
        var input = new Dictionary<string, decimal?> { ["NettoMensile"] = 1_500m };

        var risultato = Dominio.Esegui(input, new Dictionary<string, object?> { ["variante"] = "pensionato-inps" });

        Assert.NotEmpty(risultato.Uscite);
        Assert.Equal(300.00m, risultato.Uscite["RataMassima"]);
    }

    // Blocco 2b (ordine-lavoro-demo-vendibile.md, 2 settembre 2026): il fallback che ha risolto il
    // netto mensile diventa il primo passaggio della catena, nominato col nome REALE del campo — non
    // un'etichetta italiana — così il traduttore può risalire al documento di provenienza.

    [Fact]
    public void Passaggio_netto_nomina_NettoMensileCertificato_quando_e_quello_a_risolvere()
    {
        var input = new Dictionary<string, decimal?>
        {
            ["NettoMensileCertificato"] = 1_500m,
            ["TfrMaturato"] = 3_000m,
        };

        var risultato = Dominio.Esegui(input, ParametriPrivato);

        Assert.Equal("NettoMensileCertificato", risultato.Passaggi[0].Nome);
        Assert.Equal(1_500m, risultato.Passaggi[0].Valore);
    }

    [Fact]
    public void Passaggio_netto_nomina_NettoMensileLordoCessioni_quando_e_il_terzo_fallback_a_risolvere()
    {
        // Caso Cabrini (04-doppio-quinto): dipendente pubblico, nessun NettoMensile/NettoMensileCertificato
        // su nessun documento — solo l'accredito ricorrente dell'estratto conto (concetto canonico
        // NettoMensileLordoCessioni). Il terzo fallback deve essere nominato esplicitamente, non
        // confuso con gli altri due.
        var input = new Dictionary<string, decimal?> { ["NettoMensileLordoCessioni"] = 1_591m };

        var risultato = Dominio.Esegui(input, new Dictionary<string, object?> { ["variante"] = "dipendente-pubblico" });

        Assert.Equal("NettoMensileLordoCessioni", risultato.Passaggi[0].Nome);
        Assert.Equal(1_591m, risultato.Passaggi[0].Valore);
    }

    [Fact]
    public void Passaggio_tfr_presente_solo_per_dipendente_privato()
    {
        var inputPrivato = new Dictionary<string, decimal?> { ["NettoMensile"] = 1_500m, ["TfrMaturato"] = 3_000m };
        var risultatoPrivato = Dominio.Esegui(inputPrivato, ParametriPrivato);
        Assert.Contains(risultatoPrivato.Passaggi, p => p.Nome == "TfrMaturato");

        var inputPensionato = new Dictionary<string, decimal?> { ["NettoMensile"] = 1_500m };
        var risultatoPensionato = Dominio.Esegui(inputPensionato, new Dictionary<string, object?> { ["variante"] = "pensionato-inps" });
        Assert.DoesNotContain(risultatoPensionato.Passaggi, p => p.Nome == "TfrMaturato");
    }

    [Fact]
    public void Passaggio_cessioni_assente_se_il_dato_non_e_arrivato_da_nessun_documento()
    {
        // Nessuna riga fabbricata per un dato che non è mai arrivato — a differenza del valore 0 usato
        // internamente dal calcolo (deliberato, vedi il test sopra), qui l'assenza del dato non deve
        // produrre un passaggio "CessioniODelegheInCorso" fasullo.
        var input = new Dictionary<string, decimal?> { ["NettoMensile"] = 1_500m, ["TfrMaturato"] = 3_000m };
        var risultato = Dominio.Esegui(input, ParametriPrivato);
        Assert.DoesNotContain(risultato.Passaggi, p => p.Nome == "CessioniODelegheInCorso");
    }

    // Blocco 2-BIS (ordine-lavoro-demo-vendibile.md, 2 settembre 2026): l'attestazione dell'ente
    // (QuotaCedibileAttestata/QuotaCedibile) diventa un passaggio esplicito, in testa alla catena, ma
    // non sostituisce mai il calcolo sul quinto teorico — caso Cabrini: attestazione 0,00, quinto
    // teorico reale, esito idoneo (mai un falso rifiuto).

    [Fact]
    public void Attestazione_statale_presente_diventa_il_primo_passaggio_senza_sostituire_il_calcolo()
    {
        // Replica 288-cabrini: QuotaCedibileAttestata attestata a 0,00, ma il netto (terzo fallback,
        // NettoMensileLordoCessioni) è reale — la Rata massima deve restare quella vera, non zero.
        var input = new Dictionary<string, decimal?>
        {
            ["NettoMensileLordoCessioni"] = 1_591m,
            ["QuotaCedibileAttestata"] = 0m,
        };

        var risultato = Dominio.Esegui(input, new Dictionary<string, object?> { ["variante"] = "dipendente-pubblico" });

        Assert.Equal("QuotaCedibileAttestata", risultato.Passaggi[0].Nome);
        Assert.Equal(0m, risultato.Passaggi[0].Valore);
        Assert.Equal(318.20m, risultato.Uscite["RataMassima"]); // mai azzerata dall'attestazione a 0
    }

    [Fact]
    public void Attestazione_pensionato_usa_QuotaCedibile_come_nome_di_campo()
    {
        var input = new Dictionary<string, decimal?> { ["NettoMensile"] = 1_500m, ["QuotaCedibile"] = 275m };

        var risultato = Dominio.Esegui(input, new Dictionary<string, object?> { ["variante"] = "pensionato-inps" });

        Assert.Equal("QuotaCedibile", risultato.Passaggi[0].Nome);
        Assert.Equal(275m, risultato.Passaggi[0].Valore);
    }

    [Fact]
    public void Nessuna_attestazione_produce_un_passaggio_di_chiusura_che_dichiara_il_quinto_teorico()
    {
        var input = new Dictionary<string, decimal?> { ["NettoMensile"] = 1_500m, ["TfrMaturato"] = 3_000m };

        var risultato = Dominio.Esegui(input, ParametriPrivato);

        var chiusura = Assert.Single(risultato.Passaggi, p => p.Nome == "Quinto teorico (nessuna attestazione)");
        Assert.Equal(risultato.Uscite["RataMassima"], chiusura.Valore);
    }

    // Doppio quinto — non applicabilità per platea (ordine-lavoro-demo-vendibile.md, Blocco 2-BIS):
    // la delega di pagamento non è ammessa per un pensionato INPS (l'ente non presta l'accettazione
    // volontaria che richiede) — va detto quando la domanda si pone (cessioni/deleghe già in corso
    // presenti), non su ogni pratica pensionato.

    [Fact]
    public void Delega_segnalata_non_applicabile_su_pensionato_con_cessioni_gia_in_corso()
    {
        var input = new Dictionary<string, decimal?> { ["NettoMensile"] = 1_500m, ["CessioniODelegheInCorso"] = 100m };

        var risultato = Dominio.Esegui(input, new Dictionary<string, object?> { ["variante"] = "pensionato-inps" });

        Assert.Contains(risultato.Passaggi, p => p.Nome == "Delega di pagamento (secondo quinto)" && p.Descrizione.Contains("Non applicabile", StringComparison.Ordinal));
    }

    [Fact]
    public void Delega_non_segnalata_su_pensionato_senza_cessioni_in_corso()
    {
        var input = new Dictionary<string, decimal?> { ["NettoMensile"] = 1_500m };

        var risultato = Dominio.Esegui(input, new Dictionary<string, object?> { ["variante"] = "pensionato-inps" });

        Assert.DoesNotContain(risultato.Passaggi, p => p.Nome == "Delega di pagamento (secondo quinto)");
    }

    [Fact]
    public void Delega_non_segnalata_per_platee_diverse_dal_pensionato()
    {
        var input = new Dictionary<string, decimal?> { ["NettoMensile"] = 1_500m, ["TfrMaturato"] = 3_000m, ["CessioniODelegheInCorso"] = 100m };

        var risultato = Dominio.Esegui(input, ParametriPrivato);

        Assert.DoesNotContain(risultato.Passaggi, p => p.Nome == "Delega di pagamento (secondo quinto)");
    }

    [Fact]
    public void CessioniODelegheInCorso_assente_e_trattato_come_zero_deliberatamente()
    {
        // A differenza di NettoMensile/TfrMaturato, questo campo è obbligatorio:false per costruzione
        // dello schema — assente e zero sono la stessa cosa qui, non un dato mancante travestito.
        var input = new Dictionary<string, decimal?> { ["NettoMensile"] = 1_500m, ["TfrMaturato"] = 3_000m };

        var risultato = Dominio.Esegui(input, ParametriPrivato);

        Assert.NotEmpty(risultato.Uscite);
        Assert.Equal(0m, risultato.Uscite["QuotaGiaImpegnata"]);
        Assert.Null(risultato.Motivo);
    }

    // F3.7 (07-roadmap-work-package.md): durata_mesi/tasso_annuo_nominale, in ordine, dal SECCI
    // (DurataMesi/NumeroRate, Tan) — mai i parametri statici della definizione quando il dato del
    // fascicolo è disponibile. Numeri di riferimento verificati indipendentemente a mano (script
    // Python separato, non questo codice) per 277-antonello/288-cabrini/304-treccani prima del
    // commit — vedi strumenti-temp/rapporto-F3.7.md.

    [Fact]
    public void DurataMesi_e_Tan_del_Secci_sostituiscono_i_parametri_di_definizione()
    {
        // Replica 277-antonello: netto certificato 1528.50, TFR 5521.50 (sopra soglia, nessun
        // vincolo), Secci Tan=8.69% DurataMesi=84 — erogabile atteso 19187.56 (calcolo a mano).
        var input = new Dictionary<string, decimal?>
        {
            ["NettoMensileCertificato"] = 1_528.50m,
            ["TfrMaturato"] = 5_521.50m,
            ["DurataMesi"] = 84m,
            ["Tan"] = 8.69m,
        };
        var parametri = new Dictionary<string, object?>(ParametriPrivato) { ["durata_mesi"] = 120, ["tasso_annuo_nominale"] = 0.08 };

        var risultato = Dominio.Esegui(input, parametri);

        Assert.Equal(305.70m, risultato.Uscite["RataMassima"]);
        Assert.Equal(19_187.56m, risultato.Uscite["ImportoErogabileStimato"]);
        Assert.Contains(risultato.Passaggi, p => p.Nome == "DurataMesi" && p.Valore == 84m);
        Assert.Contains(risultato.Passaggi, p => p.Nome == "Tan" && p.Valore == 0.0869m);
    }

    [Fact]
    public void NumeroRate_usato_quando_DurataMesi_assente()
    {
        var input = new Dictionary<string, decimal?>
        {
            ["NettoMensile"] = 1_500m,
            ["TfrMaturato"] = 3_000m,
            ["NumeroRate"] = 60m,
        };

        var risultato = Dominio.Esegui(input, ParametriPrivato);

        Assert.Contains(risultato.Passaggi, p => p.Nome == "NumeroRate" && p.Valore == 60m);
    }

    [Fact]
    public void Senza_Secci_i_parametri_di_definizione_restano_il_fallback_dichiarato()
    {
        var input = new Dictionary<string, decimal?> { ["NettoMensile"] = 1_500m, ["TfrMaturato"] = 3_000m };
        var parametri = new Dictionary<string, object?>(ParametriPrivato) { ["durata_mesi"] = 120, ["tasso_annuo_nominale"] = 0.08 };

        var risultato = Dominio.Esegui(input, parametri);

        Assert.Contains(risultato.Passaggi, p => p.Nome == "Durata (parametro di definizione)" && p.Valore == 120m);
        Assert.Contains(risultato.Passaggi, p => p.Nome == "Tasso (parametro di definizione)" && p.Valore == 0.08m);
    }

    // F3.8 (difetto D8, docs-prodotto/08-decisioni-e-rischi.md D-16): fascicolo SINTETICO — nessun
    // fascicolo "privato senza certificato con cessione in corso" esiste oggi nel corpus (verificato:
    // tutti i 19 fascicoli privato di data/demo_per_caso/ e tutti gli 11 di data/cqs-demo hanno un
    // CertificatoStipendioQuotaCedibile). Criterio di accettazione esplicito del WP: "test con un
    // fascicolo sintetico ... rata e quota residua corrette (calcolo a mano nel test)".

    [Fact]
    public void Privato_senza_certificato_con_cessione_in_corso_non_sottrae_la_cessione_due_volte()
    {
        // Fascicolo sintetico: solo BustaPaga.NettoMensile (1200, GIÀ AL NETTO di 200 di cessioni già
        // in corso) — nessun CertificatoStipendioQuotaCedibile. Calcolo a mano (D8 corretto): base =
        // 1200 + 200 = 1400 (lordo). RataMassima = 1400*0,20 = 280,00. LimiteCumulo (40%) =
        // 1400*0,40 = 560,00. CapacitaResidua = 560,00-200,00 = 360,00. QuotaResidua =
        // min(280,00; 360,00) = 280,00.
        var input = new Dictionary<string, decimal?>
        {
            ["NettoMensile"] = 1_200m, // BustaPaga — nessun NettoMensileCertificato in questa pratica
            ["CessioniODelegheInCorso"] = 200m,
            ["TfrMaturato"] = 5_000m, // sopra soglia, nessun vincolo TFR
        };

        var risultato = Dominio.Esegui(input, ParametriPrivato);

        Assert.Equal(280.00m, risultato.Uscite["RataMassima"]);
        Assert.Equal(280.00m, risultato.Uscite["QuotaResidua"]);

        // Prova diretta del bug evitato: SENZA il fix D8, la base sarebbe rimasta 1200 (non 1400) —
        // RataMassima 240,00, non 280,00. Il valore corretto è più ALTO di quello buggato: la cessione
        // sottratta due volte abbassava artificialmente rata e quota, mai il contrario.
        Assert.NotEqual(240.00m, risultato.Uscite["RataMassima"]);

        // Passaggio esplicito (WP: "con passaggio dichiarato") — il netto grezzo di busta paga E
        // l'aggiustamento sono entrambi visibili, mai una somma nascosta in un unico numero.
        Assert.Contains(risultato.Passaggi, p => p.Nome == "NettoMensile" && p.Valore == 1_200m);
        Assert.Contains(risultato.Passaggi, p => p.Nome == "Base di calcolo (netto in busta + cessioni già in corso)" && p.Valore == 1_400m);
    }

    [Fact]
    public void Netto_non_aggiustato_quando_le_cessioni_sono_zero()
    {
        // Nessuna cessione in corso: la base resta il netto in busta, invariata (l'aggiustamento non
        // deve scattare quando non c'è nulla da correggere).
        var input = new Dictionary<string, decimal?> { ["NettoMensile"] = 1_200m, ["TfrMaturato"] = 5_000m };

        var risultato = Dominio.Esegui(input, ParametriPrivato);

        Assert.Equal(240.00m, risultato.Uscite["RataMassima"]); // 1200*0.20, nessun aggiustamento
        Assert.DoesNotContain(risultato.Passaggi, p => p.Nome == "Base di calcolo (netto in busta + cessioni già in corso)");
    }

    [Fact]
    public void Netto_non_aggiustato_per_pensionato_perche_il_campo_e_gia_al_lordo()
    {
        // Pensionato: ObisM/ComunicazioneCedibilitaInps.NettoMensile è verificato AL LORDO sui dati
        // reali (D8, punto 5 del dossier F3.8) — l'aggiustamento D8 si applica SOLO al dipendente
        // privato, mai qui (sommare le cessioni un'altra volta sarebbe stavolta IL bug, non il fix).
        var input = new Dictionary<string, decimal?> { ["NettoMensile"] = 1_200m, ["CessioniODelegheInCorso"] = 200m };

        var risultato = Dominio.Esegui(input, new Dictionary<string, object?> { ["variante"] = "pensionato-inps" });

        Assert.Equal(240.00m, risultato.Uscite["RataMassima"]); // 1200*0.20, non 1400*0.20
        Assert.DoesNotContain(risultato.Passaggi, p => p.Nome == "Base di calcolo (netto in busta + cessioni già in corso)");
    }
}
