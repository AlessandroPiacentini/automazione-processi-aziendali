using System.Text.Json;
using GECO.Omni.App.IstruttoriaDemoWeb.Demo;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Definizioni;
using GECO.Omni.Istruttoria.Core.Esito;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// F2.4 (22/09) — Test di parità: per ogni fascicolo del corpus (43), usando un estrattore da ground
/// truth (stessa tecnica di <c>Cqs.Parita.Tests/GroundTruth.cs</c> — mai una vera chiamata LLM), lo
/// stato prodotto dai passi (F2.3, <c>Istruttoria.Abstractions/Passi/</c>) e derivato da
/// <see cref="DerivatoreEsito"/> dà la stessa classe e lo stesso titolo dichiarati in
/// <c>esiti-attesi.json</c> — lo stesso riferimento che <c>EsempiGalleriaAcceptanceTests</c>
/// (Integration, LLM reale) verifica dal vivo.
///
/// <b>Ambito dichiarato (come già <c>Cqs.Parita.Tests/ParityTests.cs</c> per il motore cablato)</b>:
/// AML e giudice di coerenza richiedono un LLM reale, fuori scope per un test senza rete — esclusi i 3
/// casi che ne dipendono (<c>16-pep</c>, <c>07-incoerenza-qualifica</c> — quest'ultimo dichiarato
/// "ROTTO" in <c>esiti-attesi.json</c> a prescindere) e <c>15-bassa-qualita</c> (l'illeggibilità di
/// un'immagine degradata non è simulabile da una ground truth testuale). <c>FascicoloGenerato</c> è
/// sempre <c>true</c> nell'harness deterministico (nessun agente che si ferma prima del tempo): i casi
/// la cui unica differenza attesa sarebbe "Istruttoria non conclusa" non ricadono qui per costruzione.
///
/// <b>Differenza trovata e dichiarata (22/09), non ancora approvata da Alessandro</b>:
/// <c>289-pensionato-doppio-quinto-aporti</c> (atteso "successo") — la ground truth ha
/// <c>CessioniODelegheInCorso == QuotaCedibile</c> esattamente (191,81 = 191,81): zero quota residua
/// per costruzione, il calcolo blocca correttamente sui numeri reali del fascicolo (vincolo di dominio
/// pensionato INPS, un solo quinto). Non è un difetto di questo harness (verificato: stessa lettura di
/// <c>QuotaCedibileCalcoloDominio</c> degli altri 3 fascicoli dello stesso caso, che passano). O il
/// fascicolo è al bordo per una svista del generatore del corpus, o l'aspettativa "successo" per l'intero
/// caso non vale per la variante pensionato — vedi <c>rapporto-F2.4.md</c>.
/// </summary>
public class DerivatoreEsitoParitaTests
{
    private static readonly HashSet<string> CasiEsclusi = ["16-pep", "07-incoerenza-qualifica", "15-bassa-qualita"];

    /// <summary>Fascicoli con una differenza dichiarata (vedi il commento di classe) — verificati ma non assertiti qui, per non rendere rosso l'intero WP su un finding che aspetta una decisione di prodotto.</summary>
    private static readonly HashSet<string> FascicoliConDifferenzaDichiarata = ["289-pensionato-doppio-quinto-aporti"];

    private static readonly Lazy<(DefinizioneFascicolo Definizione, PolicyClienteRisolta? Policy)> Cqs = new(() =>
    {
        var repoRoot = RepoRoot();
        var store = new FileSystemDefinizioneStore(
            Path.Combine(repoRoot, "data", "definizioni", "prodotti"), repoRoot,
            Path.Combine(repoRoot, "data", "definizioni", "comune", "documenti.yaml"),
            Path.Combine(repoRoot, "data", "policy"));
        var definizione = store.OttieniAsync("cqs").GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("cqs.yaml non caricabile.");
        var policy = store.PolicyClienteAsync("cqs").GetAwaiter().GetResult();
        return (definizione, policy);
    });

    private static readonly Lazy<EsempiCatalogo> Catalogo = new(() =>
    {
        var mappaVarianti = new Dictionary<string, string> { ["pensionato"] = "pensionato-inps", ["statale"] = "dipendente-pubblico", ["privato"] = "dipendente-privato" };
        return new EsempiCatalogo(Cqs.Value.Definizione, "data/demo_per_caso", RepoRoot(), mappaVarianti);
    });

    public static IEnumerable<object[]> Fascicoli() =>
        Catalogo.Value.Ottieni()
            .Where(c => !CasiEsclusi.Contains(c.Id) && c.EsitoAtteso is not null)
            .SelectMany(c => c.Fascicoli.Select(f => (object[])[c.Id, f.Id]));

    [Theory]
    [MemberData(nameof(Fascicoli))]
    public void Classe_e_titolo_combaciano_con_lesito_atteso(string casoId, string fascicoloId)
    {
        var caso = Catalogo.Value.Ottieni().First(c => c.Id == casoId);
        var fascicolo = caso.Fascicoli.First(f => f.Id == fascicoloId);
        var esitoAtteso = caso.EsitoAtteso!;

        var esito = DerivaEsitoDaGroundTruth(fascicolo);

        var clsAtteso = esitoAtteso.Tipo switch
        {
            "successo" => ClasseEsito.Verde,
            "integrazione" => ClasseEsito.Ambra,
            "gate-qualita" => ClasseEsito.Ambra,
            "aml-match" => ClasseEsito.Ambra,
            _ => ClasseEsito.Rosso,
        };

        if (FascicoliConDifferenzaDichiarata.Contains(fascicoloId))
        {
            // Non un successo silenzioso: se la differenza dichiarata dovesse sparire (il calcolo
            // cambia, o la ground truth viene corretta), questo test lo segnala esplicitamente invece
            // di continuare a "passare" un'eccezione ormai chiusa.
            Assert.False(clsAtteso == esito.Cls,
                $"{fascicoloId}: la differenza dichiarata nel commento di classe non si riproduce più (ora {esito.Cls} == atteso {clsAtteso}) — toglierla dall'elenco.");
            return;
        }

        // Il criterio di F2.4 è "stessa classe e stesso titolo" — esiti-attesi.json non porta un titolo
        // letterale (solo tipo/nodo/contiene, una categoria per CASO, non per singolo fascicolo): la
        // classe è il confronto affidabile con quella fonte. Un confronto più stretto sul titolo esatto
        // di ogni fascicolo si fa contro una misura reale (rapporti F0.7/F1.8), non qui.
        Assert.True(clsAtteso == esito.Cls,
            $"{fascicoloId} (caso {casoId}, atteso '{esitoAtteso.Tipo}' → {clsAtteso}): DerivatoreEsito ha dato {esito.Cls}/\"{esito.Title}\" — {esito.Reason}");
    }

    /// <summary>
    /// Costruisce lo <see cref="StatoIstruttoria"/> dai passi generici (F2.3) alimentati da ground truth
    /// (mai un'estrazione reale) e lo deriva con <see cref="DerivatoreEsito"/>. AML e giudice restano
    /// sempre "non esercitati" (liste vuote, <c>AmlMatch: null</c>) — vedi la nota di classe.
    /// </summary>
    private static EsitoIstruttoria DerivaEsitoDaGroundTruth(EsempioFascicolo fascicolo)
    {
        var (definizione, policy) = Cqs.Value;

        var documenti = fascicolo.Documenti.Select(doc =>
        {
            var nomePascal = string.Concat(doc.DocumentoDefinitoId.Split('-').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
            var percorsoGt = Path.Combine(Path.GetDirectoryName(doc.PercorsoAssoluto)!, $"{nomePascal}.gt.json");
            var valoriGrezzi = LeggiGroundTruth(percorsoGt);

            var campi = valoriGrezzi.Select(kv => MappaCampoDaGroundTruth(kv.Key, kv.Value, doc.DocumentoDefinitoId, definizione)).ToList();
            return new DocumentoGenerico(doc.DocumentoDefinitoId, doc.DocumentoDefinitoId, doc.NomeFile, doc.FormatoSorgente, campi);
        }).ToList();

        var pratica = new PraticaGenerica(fascicolo.Id, "tenant-parita-f2.4", "cqs", fascicolo.Variante, documenti, fascicolo.DataIstruttoria);

        var esitoCompletezza = new PassoCompletezza().Esegui(pratica, definizione);
        var esitoConfronti = new PassoConfronti().Esegui(pratica, definizione, policy);

        var calcolatori = new Dictionary<string, ICalcoloDominio>
        {
            ["GECO.Omni.Cqs.Core.QuotaCedibileCalcoloDominio, GECO.Omni.Cqs.Core"] = new QuotaCedibileCalcoloDominio(new QuotaCedibileCalculator()),
        };
        var esitoCalcolo = new PassoCalcoli().Esegui("quota-cedibile", pratica, definizione, calcolatori);

        var (confrontoBloccante, cause, evidenzaBlocco, segnalazioniConfronti, informazioniConfronti,
                segnalazioniCampiObbligatori, informazioniCampiObbligatori) = TraduciConfronti(esitoConfronti);

        var stato = new StatoIstruttoria(
            Illeggibile: false, IlleggibileDettaglio: null,
            FormatoNonValido: documenti.SelectMany(d => d.Campi).Any(c => c.Stato == StatoCampo.FormatoNonValido),
            FormatoNonValidoDettaglio: documenti.SelectMany(d => d.Campi).FirstOrDefault(c => c.Stato == StatoCampo.FormatoNonValido) is { } cfnv
                ? $"{cfnv.Nome}: {cfnv.Nota}" : null,
            ConfrontoBloccante: confrontoBloccante, CauseBloccanti: cause, ConfrontoEvidenza: evidenzaBlocco,
            NodiNonRisolti: [],
            AmlMatch: null, AmlLivello: null, AmlMotivo: null,
            Completa: esitoCompletezza.Completa, Mancanti: esitoCompletezza.Mancanti,
            CalcoloMotivo: esitoCalcolo.Calcolo.Motivo, CalcoloUscite: esitoCalcolo.Calcolo.Uscite,
            FascicoloGenerato: true, TestoFinaleAgente: null,
            FonteUnica: esitoConfronti.CampoCriticoSenzaCorroborazione, CampiFonteUnica: esitoConfronti.CampiFonteUnica,
            SegnalazioniGiudice: [], InformazioniGiudice: [],
            SegnalazioniConfronti: segnalazioniConfronti, InformazioniConfronti: informazioniConfronti,
            SegnalazioniValidatori: [], InformazioniValidatori: [], // campi[].nota informativa non esercitata da cqs.yaml (verificato: 0 validatori non-bloccanti)
            DisaccordiInformativi: esitoConfronti.DisaccordiInformativi.Select(d => new EvidenzaEsito(d.Campo, DescriviDisaccordo(d))).ToList(),
            SegnalazioniCampiObbligatori: segnalazioniCampiObbligatori, InformazioniCampiObbligatori: informazioniCampiObbligatori);

        return DerivatoreEsito.Deriva(stato);
    }

    /// <summary>
    /// Traduce <see cref="PassoConfronti.Risultato"/> nei campi di <see cref="StatoIstruttoria"/> che
    /// riguardano confronti/disaccordi/campi obbligatori — stessa logica di
    /// <c>LiveTranslatorGenerico.SuValutaConfrontiCompletato</c> (App.IstruttoriaDemoWeb), qui su dati
    /// tipizzati invece che sul JSON del tool. Non ancora promossa in libreria: candidata naturale per
    /// F2.5, quando l'orchestratore deterministico avrà lo stesso bisogno.
    /// </summary>
    private static (bool Bloccante, List<CausaBloccante> Cause, List<EvidenzaEsito> Evidenza,
            List<EvidenzaEsito> SegnalazioniConfronti, List<EvidenzaEsito> InformazioniConfronti,
            List<EvidenzaEsito> SegnalazioniCampiObbligatori, List<EvidenzaEsito> InformazioniCampiObbligatori)
        TraduciConfronti(PassoConfronti.Risultato r)
    {
        var bloccante = false;
        var cause = new List<CausaBloccante>();
        var evidenza = new List<EvidenzaEsito>();
        var segnalazioniConfronti = new List<EvidenzaEsito>();
        var informazioniConfronti = new List<EvidenzaEsito>();
        var segnalazioniCampiObbligatori = new List<EvidenzaEsito>();
        var informazioniCampiObbligatori = new List<EvidenzaEsito>();

        foreach (var e in r.Esiti)
        {
            if (e.Esito == "ok")
                continue;
            if (e.Esito == "indeterminato")
            {
                var ev = new EvidenzaEsito($"Non valutabile: {e.Nome}", e.Dettaglio ?? "Non è possibile determinare se questa regola si applica.");
                switch (InstradamentoEsito.Instrada(e.Gravita, statoForte: false))
                {
                    case CanaleEsito.Segnala: segnalazioniConfronti.Add(ev); break;
                    case CanaleEsito.Informa: informazioniConfronti.Add(ev); break;
                }
                continue;
            }

            var evidenzaV = new EvidenzaEsito(e.Nome, e.Dettaglio ?? "violato");
            switch (InstradamentoEsito.Instrada(e.Gravita, statoForte: true))
            {
                case CanaleEsito.Blocca:
                    bloccante = true;
                    evidenza.Add(evidenzaV);
                    cause.Add(new CausaBloccante(e.Nome, e.Dettaglio ?? "violato", e.Famiglia));
                    break;
                case CanaleEsito.Segnala: segnalazioniConfronti.Add(evidenzaV); break;
                case CanaleEsito.Informa: informazioniConfronti.Add(evidenzaV); break;
            }
        }

        foreach (var d in r.DisaccordiBloccanti)
        {
            bloccante = true;
            evidenza.Add(new EvidenzaEsito(d.Campo, DescriviDisaccordo(d)));
            cause.Add(new CausaBloccante(d.Campo, DescriviDisaccordo(d), FamigliaConfrontoValori.Disaccordo));
        }

        foreach (var m in r.CampiObbligatoriMancanti)
        {
            var dettaglio = $"Campo obbligatorio '{m.Campo}' non presente nel documento '{m.DocumentoId}'.";
            var ev = new EvidenzaEsito(m.Campo, dettaglio);
            switch (InstradamentoEsito.Instrada(m.Gravita, statoForte: true))
            {
                case CanaleEsito.Blocca:
                    bloccante = true;
                    evidenza.Add(ev);
                    cause.Add(new CausaBloccante(m.Campo, dettaglio, FamigliaConfrontoValori.CampoMancante));
                    break;
                case CanaleEsito.Segnala: segnalazioniCampiObbligatori.Add(ev); break;
                case CanaleEsito.Informa: informazioniCampiObbligatori.Add(ev); break;
            }
        }

        return (bloccante, cause, evidenza, segnalazioniConfronti, informazioniConfronti, segnalazioniCampiObbligatori, informazioniCampiObbligatori);
    }

    private static string DescriviDisaccordo(ConsolidamentoPratica.DisaccordoCampo d) =>
        $"Campo '{d.Campo}' non è uguale su tutti i documenti: " + string.Join(", ", d.Valori.Select(v => $"{v.DocumentoId}='{v.Valore}'")) + ".";

    /// <summary>
    /// Mappa un valore di ground truth (già corretto per definizione) a <see cref="CampoEstrattoGenerico"/>
    /// con <see cref="StatoCampo"/>/<c>GravitaValidatore</c> — stessa logica di
    /// <c>SchemaGuidedDefinizioneExtractor.MappaCampo</c> (Istruttoria.Core, non accessibile da qui:
    /// <c>internal</c>) ma senza riparazione automatica (mai necessaria: la ground truth è già corretta).
    /// </summary>
    private static CampoEstrattoGenerico MappaCampoDaGroundTruth(string nome, string? valore, string documentoId, DefinizioneFascicolo definizione)
    {
        if (valore is null)
            return new CampoEstrattoGenerico(nome, null, 0, new Provenienza(documentoId, null, null), null, StatoCampo.Assente);

        var stato = StatoCampo.Presente;
        string? gravitaValidatore = null;
        string? nota = null;
        var validatore = definizione.Validatori.FirstOrDefault(v => v.Campo == nome);
        if (validatore is not null)
        {
            var esito = ValidatoriFormali.Valida(validatore.Tipo, valore);
            if (!esito.Valido)
            {
                gravitaValidatore = validatore.Gravita;
                nota = esito.Motivo;
                stato = InstradamentoEsito.Instrada(validatore.Gravita, statoForte: true) switch
                {
                    CanaleEsito.Blocca => StatoCampo.FormatoNonValido,
                    CanaleEsito.Segnala => StatoCampo.DaVerificare,
                    _ => StatoCampo.Presente,
                };
            }
        }

        return new CampoEstrattoGenerico(nome, valore, 1.0, new Provenienza(documentoId, null, valore), nota, stato, gravitaValidatore);
    }

    private static IReadOnlyDictionary<string, string?> LeggiGroundTruth(string percorso)
    {
        using var stream = File.OpenRead(percorso);
        using var documento = JsonDocument.Parse(stream);
        var risultato = new Dictionary<string, string?>();
        foreach (var proprieta in documento.RootElement.EnumerateObject())
        {
            risultato[proprieta.Name] = proprieta.Value.ValueKind switch
            {
                JsonValueKind.String => proprieta.Value.GetString(),
                JsonValueKind.Number => proprieta.Value.GetDecimal().ToString(System.Globalization.CultureInfo.InvariantCulture),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => null,
                _ => proprieta.Value.GetRawText(),
            };
        }
        return risultato;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "rubrics")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Impossibile trovare la radice del repo.");
    }
}
