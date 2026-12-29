using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace GECO.Omni.Istruttoria.Core.Definizioni;

/// <summary>
/// Valida una <see cref="DefinizioneFascicolo"/> secondo le regole V1–V18 (spec §3.4). Tutte le regole
/// sono bloccanti. Ogni errore ha file/riga/colonna/messaggio in italiano — mai uno stacktrace.
/// </summary>
public static partial class DefinizioneValidator
{
    private static readonly Regex IdDefinizioneRegex = IdDefinizionePattern();
    private static readonly Regex IdDocumentoRegex = IdDocumentoPattern();
    private static readonly Regex NomeCampoRegex = NomeCampoPattern();

    [GeneratedRegex(@"^[a-z0-9-]{2,40}$")]
    private static partial Regex IdDefinizionePattern();

    [GeneratedRegex(@"^[a-z0-9-]{2,60}$")]
    private static partial Regex IdDocumentoPattern();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]*$")]
    private static partial Regex NomeCampoPattern();

    /// <param name="d">Il modello deserializzato da validare.</param>
    /// <param name="radice">La radice dell'albero YAML sorgente, per riportare riga/colonna di ogni errore.</param>
    /// <param name="nomeFile">Il nome del file, riportato in ogni <see cref="ErroreDefinizione"/>.</param>
    /// <param name="idGiaCaricati">Gli id delle altre definizioni già caricate nella stessa sessione (regola V2).</param>
    /// <param name="radiceRepo">Cartella base per risolvere <c>giudice.rubrica</c> (regola V17) quando è un percorso relativo — tipicamente la radice del repository. <c>null</c> risolve rispetto alla directory di lavoro corrente.</param>
    public static RisultatoValidazione Valida(
        DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, IReadOnlyCollection<string> idGiaCaricati, string? radiceRepo = null)
    {
        var errori = new List<ErroreDefinizione>();

        ValidaV1(d, radice, nomeFile, errori);
        ValidaV2(d, radice, nomeFile, idGiaCaricati, errori);
        ValidaV3(d, radice, nomeFile, errori);
        ValidaV4(d, radice, nomeFile, errori);
        // Punto 3: i concetti canonici (nomi virtuali,
        // mai un campo reale di nessun documento — MontanteFinanziamento risolto da ConsolidamentoPratica
        // da Secci.ImportoTotaleCredito/AllegatoB1Noipa.ImportoFinanziamento) sono ammessi ovunque un
        // nome di campo lo è: confronti[].campo (V8), espressioni (V9), calcoli[].input (V10) — stesso
        // insieme, stessa fonte di verità, un concetto canonico non è "quasi un campo", è un campo agli
        // occhi di chi scrive un confronto.
        var nomiCampo = d.Documenti.SelectMany(doc => doc.Campi).Select(c => c.Nome).Where(n => n.Length > 0)
            .Concat(d.ConcettiCanonici.Select(c => c.Nome).Where(n => n.Length > 0))
            .ToHashSet();
        var idDocumento = d.Documenti.Select(doc => doc.Id).Where(id => id.Length > 0).ToHashSet();
        var idVariante = d.Varianti.Select(v => v.Id).Where(id => id.Length > 0).ToHashSet();
        ValidaV5(d, radice, nomeFile, idDocumento, errori);
        ValidaV6(d, radice, nomeFile, idVariante, errori);
        ValidaV7(d, radice, nomeFile, errori);
        ValidaV8(d, radice, nomeFile, nomiCampo, errori);
        ValidaV9(d, radice, nomeFile, nomiCampo, errori);
        ValidaV10(d, radice, nomeFile, nomiCampo, errori);
        ValidaV11(d, radice, nomeFile, errori);
        ValidaV12(d, radice, nomeFile, errori);
        ValidaV13(d, radice, nomeFile, errori);
        ValidaV14(d, radice, nomeFile, errori);
        ValidaV15(d, radice, nomeFile, errori);
        ValidaV16(d, radice, nomeFile, nomiCampo, errori);
        ValidaV17(d, radice, nomeFile, radiceRepo, errori);
        ValidaV18(d, radice, nomeFile, errori);
        ValidaV25(d, radice, nomeFile, errori);
        // Tappa 1.4: i cinque vocabolari chiusi che i motori
        // consumano via switch ma che nessuna regola V verificava — scrivere 'tipo: tolleranze' invece
        // di 'tolleranza' passava tutte le regole esistenti e disattivava un controllo in silenzio.
        ValidaV26(d, radice, nomeFile, errori);
        ValidaV27(d, radice, nomeFile, errori);
        ValidaV28(d, radice, nomeFile, errori);
        ValidaV29(d, radice, nomeFile, idDocumento, errori);
        ValidaV30(d, radice, nomeFile, errori);
        // Tappa 2: trovato isolando 02-quota-satura —
        // CessioniODelegheInCorso era critico:true senza descrizione, e il modello ha assegnato il
        // valore sbagliato a un campo critico senza che nulla lo segnalasse. Stessa classe di P0 (un
        // controllo che sembra esserci e non c'è): un campo critico senza descrizione è un candidato
        // ad essere letto male in silenzio, non un dettaglio stilistico.
        ValidaV31(d, radice, nomeFile, errori);
        // D1.3: il giudice AI non decide più l'esito — solo
        // i controlli deterministici possono bloccare. 'bloccante' su giudice.gravita non è una cattiva
        // idea da scoraggiare, è un errore di caricamento: la stessa disciplina fail-loud degli altri
        // vocabolari chiusi di questo file.
        ValidaV32(d, radice, nomeFile, errori);
        ValidaV33(d, radice, nomeFile, errori);
        // Punto 3: il primo quando: mai scritto su
        // 'variante' in questo prodotto ha reso esplicito un buco — nessuna espressione booleana può
        // far fallire il caricamento quando una variante nuova viene aggiunta (risolve sempre a
        // vero/falso, mai a "non riconosciuto"). V34/V35 chiudono insieme la stessa regola di prodotto:
        // limitare per variante si fa SOLO con applica_per_variante (esaustivo, validato qui), mai con
        // quando: 'variante' — due modi per la stessa cosa divergono col tempo (già successo tre volte
        // in questa settimana di lavoro per un motivo diverso: due nomi per lo stesso concetto).
        ValidaV34(d, radice, nomeFile, idVariante, errori);
        ValidaV35(d, radice, nomeFile, errori);
        // D4: la generazione di
        // documenti (output[]) è una nuova capacità del motore, simmetrica a calcoli[] — stesse quattro
        // regole di forma/risoluzione/identificatori/pipeline di calcoli[]/pipeline (V10/V11/V12/V18),
        // scritte da zero perché output[] è una sezione nuova, non un'estensione di una esistente.
        ValidaV40(d, radice, nomeFile, errori);
        ValidaV41(d, radice, nomeFile, errori);
        ValidaV42(d, radice, nomeFile, nomiCampo, errori);
        ValidaV43(d, radice, nomeFile, errori);
        ValidaV46(d, radice, nomeFile, errori);

        return errori.Count == 0 ? RisultatoValidazione.Successo : new RisultatoValidazione(false, errori);
    }

    private static ErroreDefinizione Crea(string nomeFile, (int Riga, int Colonna) pos, string messaggio, string regola) =>
        new(nomeFile, pos.Riga, pos.Colonna, messaggio, regola);

    // V1 — schema == 1
    private static void ValidaV1(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        if (d.Schema != 1)
            errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "schema"),
                $"Il campo 'schema' deve valere 1 (versione dello schema supportata), trovato {d.Schema}.", "V1"));
    }

    // V2 — id definizione ^[a-z0-9-]{2,40}$, unico fra i file caricati
    private static void ValidaV2(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, IReadOnlyCollection<string> idGiaCaricati, List<ErroreDefinizione> errori)
    {
        var pos = NodoYaml.Posizione(radice, "id");
        if (!IdDefinizioneRegex.IsMatch(d.Id))
            errori.Add(Crea(nomeFile, pos, $"L'id della definizione '{d.Id}' non è valido: deve rispettare il formato '^[a-z0-9-]{{2,40}}$'.", "V2"));
        if (idGiaCaricati.Contains(d.Id))
            errori.Add(Crea(nomeFile, pos, $"L'id della definizione '{d.Id}' è già usato da un'altra definizione caricata.", "V2"));
    }

    // V3 — documenti[].id unici, ^[a-z0-9-]{2,60}$
    private static void ValidaV3(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        var visti = new HashSet<string>();
        for (var i = 0; i < d.Documenti.Count; i++)
        {
            var doc = d.Documenti[i];
            var pos = NodoYaml.Posizione(radice, "documenti", i, "id");
            if (!IdDocumentoRegex.IsMatch(doc.Id))
                errori.Add(Crea(nomeFile, pos, $"L'id del documento '{doc.Id}' non è valido: deve rispettare il formato '^[a-z0-9-]{{2,60}}$'.", "V3"));
            if (!visti.Add(doc.Id))
                errori.Add(Crea(nomeFile, pos, $"L'id del documento '{doc.Id}' è duplicato.", "V3"));
        }
    }

    // V4 — campi[].nome identificatore ^[A-Za-z][A-Za-z0-9]*$
    private static void ValidaV4(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Documenti.Count; i++)
        {
            var campi = d.Documenti[i].Campi;
            for (var j = 0; j < campi.Count; j++)
            {
                if (!NomeCampoRegex.IsMatch(campi[j].Nome))
                {
                    var pos = NodoYaml.Posizione(radice, "documenti", i, "campi", j, "nome");
                    errori.Add(Crea(nomeFile, pos, $"Il nome del campo '{campi[j].Nome}' non è un identificatore valido: deve rispettare il formato '^[A-Za-z][A-Za-z0-9]*$'.", "V4"));
                }
            }
        }
    }

    // V5 — ogni id in checklist.* esiste in documenti[]
    private static void ValidaV5(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, HashSet<string> idDocumento, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Checklist.Comuni.Count; i++)
        {
            var id = d.Checklist.Comuni[i];
            if (!idDocumento.Contains(id))
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "checklist", "comuni", i),
                    $"'checklist.comuni' referenzia il documento '{id}', che non esiste in 'documenti'.", "V5"));
        }

        foreach (var (variante, elenco) in d.Checklist.PerVariante)
        {
            for (var i = 0; i < elenco.Count; i++)
            {
                var id = elenco[i];
                if (!idDocumento.Contains(id))
                    errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "checklist", "per_variante", variante, i),
                        $"'checklist.per_variante.{variante}' referenzia il documento '{id}', che non esiste in 'documenti'.", "V5"));
            }
        }
    }

    // V6 — ogni chiave di per_variante esiste in varianti[]
    private static void ValidaV6(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, HashSet<string> idVariante, List<ErroreDefinizione> errori)
    {
        foreach (var chiave in d.Checklist.PerVariante.Keys)
        {
            if (!idVariante.Contains(chiave))
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "checklist", "per_variante", chiave),
                    $"'checklist.per_variante' ha una voce per la variante '{chiave}', che non esiste in 'varianti'.", "V6"));
        }
    }

    // V7 — esattamente una variante predefinita: true
    private static void ValidaV7(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        var predefinite = d.Varianti.Count(v => v.Predefinita);
        if (predefinite != 1)
            errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "varianti"),
                $"Deve esistere esattamente una variante con 'predefinita: true', trovate {predefinite}.", "V7"));
    }

    // V8 — ogni confronti[].campo esiste come campi[].nome
    private static void ValidaV8(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, HashSet<string> nomiCampo, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Confronti.Count; i++)
        {
            var campo = d.Confronti[i].Campo;
            if (campo is not null && !nomiCampo.Contains(campo))
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "confronti", i, "campo"),
                    $"Il confronto '{d.Confronti[i].Id}' referenzia il campo '{campo}', che non esiste in nessun documento.", "V8"));
        }
    }

    // V9 — ogni identificatore in espressione/quando esiste come campo o è variabile/funzione ammessa (§3.6)
    private static void ValidaV9(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, HashSet<string> nomiCampo, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Confronti.Count; i++)
        {
            var c = d.Confronti[i];
            if (c.Espressione is { Length: > 0 })
                ValidaIdentificatori(c.Espressione, nomiCampo, nomeFile, NodoYaml.Posizione(radice, "confronti", i, "espressione"), errori);
            if (c.Quando is { Length: > 0 })
                ValidaIdentificatori(c.Quando, nomiCampo, nomeFile, NodoYaml.Posizione(radice, "confronti", i, "quando"), errori);
        }

        for (var i = 0; i < d.Fermate.Count; i++)
        {
            var f = d.Fermate[i];
            if (f.Quando is { Length: > 0 } && f.Quando != "sempre")
                ValidaIdentificatori(f.Quando, nomiCampo, nomeFile, NodoYaml.Posizione(radice, "fermate", i, "quando"), errori);
        }

        // P2: stessa disciplina per calcoli[].espressione — il
        // motore 'espressione' non deve poter referenziare un identificatore inesistente più di quanto lo possa un confronto.
        for (var i = 0; i < d.Calcoli.Count; i++)
        {
            var c = d.Calcoli[i];
            if (c.Espressione is { Length: > 0 })
                ValidaIdentificatori(c.Espressione, nomiCampo, nomeFile, NodoYaml.Posizione(radice, "calcoli", i, "espressione"), errori);
        }
    }

    private static void ValidaIdentificatori(string espressione, HashSet<string> nomiCampo, string nomeFile, (int Riga, int Colonna) pos, List<ErroreDefinizione> errori)
    {
        IReadOnlyList<Token> token;
        try
        {
            token = Tokenizer.Tokenizza(espressione);
        }
        catch (ErroreLessicaleException ex)
        {
            errori.Add(Crea(nomeFile, pos, $"Espressione '{espressione}' non valida: {ex.Message}", "V9"));
            return;
        }

        foreach (var t in token)
        {
            if (t.Tipo != TipoToken.Identificatore)
                continue;
            if (VocabolarioEspressioni.LetteraliRiservati.Contains(t.Testo))
                continue;
            if (nomiCampo.Contains(t.Testo) || VocabolarioEspressioni.VariabiliContesto.Contains(t.Testo) || VocabolarioEspressioni.FunzioniAmmesse.Contains(t.Testo))
                continue;

            errori.Add(Crea(nomeFile, pos,
                $"L'espressione '{espressione}' usa l'identificatore '{t.Testo}', che non è un campo, una variabile di contesto né una funzione ammessa.", "V9"));
        }
    }

    // V10 — ogni calcoli[].input esiste come campi[].nome
    private static void ValidaV10(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, HashSet<string> nomiCampo, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Calcoli.Count; i++)
        {
            var input = d.Calcoli[i].Input;
            for (var j = 0; j < input.Count; j++)
            {
                if (!nomiCampo.Contains(input[j]))
                    errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "calcoli", i, "input", j),
                        $"Il calcolo '{d.Calcoli[i].Id}' usa in input il campo '{input[j]}', che non esiste in nessun documento.", "V10"));
            }
        }
    }

    // V11 — calcoli[].riferimento risolve a un tipo che implementa ICalcoloDominio (motore csharp),
    // oppure calcoli[].espressione è valorizzata (motore espressione, P2 chiusura-limiti.md) — il
    // requisito specifico del motore dichiarato, comunque risolvibile prima che il calcolo giri.
    private static void ValidaV11(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Calcoli.Count; i++)
        {
            var calcolo = d.Calcoli[i];

            if (calcolo.Motore == MotoreCalcoloValori.Espressione)
            {
                if (string.IsNullOrWhiteSpace(calcolo.Espressione))
                    errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "calcoli", i, "espressione"),
                        $"Il calcolo '{calcolo.Id}' ha motore 'espressione' ma non specifica 'espressione'.", "V11"));
                continue;
            }

            if (calcolo.Motore != MotoreCalcoloValori.CSharp)
                continue;

            var pos = NodoYaml.Posizione(radice, "calcoli", i, "riferimento");
            if (string.IsNullOrWhiteSpace(calcolo.Riferimento))
            {
                errori.Add(Crea(nomeFile, pos, $"Il calcolo '{calcolo.Id}' ha motore 'csharp' ma non specifica 'riferimento'.", "V11"));
                continue;
            }

            Type? tipo;
            try
            {
                tipo = Type.GetType(calcolo.Riferimento, throwOnError: false);
            }
            catch (Exception ex) when (ex is ArgumentException or FileLoadException or BadImageFormatException)
            {
                tipo = null;
            }

            if (tipo is null)
                errori.Add(Crea(nomeFile, pos, $"Il calcolo '{calcolo.Id}' referenzia il tipo '{calcolo.Riferimento}', che non è stato trovato.", "V11"));
            else if (!typeof(ICalcoloDominio).IsAssignableFrom(tipo))
                errori.Add(Crea(nomeFile, pos, $"Il calcolo '{calcolo.Id}' referenzia il tipo '{calcolo.Riferimento}', che non implementa ICalcoloDominio.", "V11"));
        }
    }

    // V12 — pipeline[] non vuota, id unici, capacita valorizzata e nell'enum ammesso
    private static void ValidaV12(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        if (d.Pipeline.Count == 0)
        {
            errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "pipeline"), "La 'pipeline' non può essere vuota.", "V12"));
            return;
        }

        var capacitaViste = new HashSet<string>();
        var idVisti = new HashSet<string>();
        for (var i = 0; i < d.Pipeline.Count; i++)
        {
            var nodo = d.Pipeline[i];
            if (!idVisti.Add(nodo.Id))
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "pipeline", i, "id"),
                    $"L'id del nodo di pipeline '{nodo.Id}' è duplicato.", "V12"));

            var posCapacita = NodoYaml.Posizione(radice, "pipeline", i, "capacita");
            if (string.IsNullOrWhiteSpace(nodo.Capacita))
                errori.Add(Crea(nomeFile, posCapacita, $"Il nodo di pipeline '{nodo.Id}' non ha una 'capacita'.", "V12"));
            else if (!CapacitaValori.Tutte.Contains(nodo.Capacita))
                errori.Add(Crea(nomeFile, posCapacita, $"Il nodo di pipeline '{nodo.Id}' ha capacita '{nodo.Capacita}', non ammessa.", "V12"));
            else if (!capacitaViste.Add(nodo.Capacita))
                errori.Add(Crea(nomeFile, posCapacita, $"La capacita '{nodo.Capacita}' compare in più di un nodo di pipeline.", "V12"));
        }
    }

    // V13 — gravita ∈ {bloccante, attenzione, informativa}
    private static void ValidaV13(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Validatori.Count; i++)
        {
            if (!GravitaValori.Tutte.Contains(d.Validatori[i].Gravita))
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "validatori", i, "gravita"),
                    $"Il validatore sul campo '{d.Validatori[i].Campo}' ha gravità '{d.Validatori[i].Gravita}', non ammessa.", "V13"));
        }

        for (var i = 0; i < d.Confronti.Count; i++)
        {
            if (!GravitaValori.Tutte.Contains(d.Confronti[i].Gravita))
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "confronti", i, "gravita"),
                    $"Il confronto '{d.Confronti[i].Id}' ha gravità '{d.Confronti[i].Gravita}', non ammessa.", "V13"));
        }

        // Punto 1, passo B: stessa disciplina per
        // campi[].gravita — usata dal rilevatore di campi obbligatori mancanti (ConsolidamentoPratica).
        for (var i = 0; i < d.Documenti.Count; i++)
        {
            var campi = d.Documenti[i].Campi;
            for (var j = 0; j < campi.Count; j++)
            {
                if (!GravitaValori.Tutte.Contains(campi[j].Gravita))
                    errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "documenti", i, "campi", j, "gravita"),
                        $"Il campo '{campi[j].Nome}' ha gravità '{campi[j].Gravita}', non ammessa.", "V13"));
            }
        }
    }

    // V14 — campi[].tipo ∈ {string, decimal, date, int, bool}; periodo ∈ {mensile, annuo, puntuale}
    private static void ValidaV14(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Documenti.Count; i++)
        {
            var campi = d.Documenti[i].Campi;
            for (var j = 0; j < campi.Count; j++)
            {
                var campo = campi[j];
                if (!TipoCampoValori.Tutti.Contains(campo.Tipo))
                    errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "documenti", i, "campi", j, "tipo"),
                        $"Il campo '{campo.Nome}' ha tipo '{campo.Tipo}', non ammesso.", "V14"));

                if (campo.Periodo is { Length: > 0 } && !PeriodoValori.Tutti.Contains(campo.Periodo))
                    errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "documenti", i, "campi", j, "periodo"),
                        $"Il campo '{campo.Nome}' ha periodo '{campo.Periodo}', non ammesso.", "V14"));
            }
        }
    }

    // V15 — nessun ciclo in deduzione_variante
    private static void ValidaV15(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        if (d.DeduzioneVariante is null)
            return;

        var archi = d.DeduzioneVariante.Regole
            .Select((r, i) => (r.SePresente, r.Allora, Indice: i))
            .ToList();

        var stato = new Dictionary<string, int>(); // 0 = non visitato, 1 = in corso, 2 = completato
        var adiacenza = archi.GroupBy(a => a.SePresente).ToDictionary(g => g.Key, g => g.Select(a => a.Allora).ToList());

        foreach (var nodo in adiacenza.Keys)
        {
            if (stato.GetValueOrDefault(nodo) == 0 && HaCiclo(nodo, adiacenza, stato))
            {
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "deduzione_variante", "regole"),
                    "'deduzione_variante.regole' contiene un ciclo.", "V15"));
                return;
            }
        }
    }

    private static bool HaCiclo(string nodo, Dictionary<string, List<string>> adiacenza, Dictionary<string, int> stato)
    {
        stato[nodo] = 1;
        if (adiacenza.TryGetValue(nodo, out var vicini))
        {
            foreach (var vicino in vicini)
            {
                var s = stato.GetValueOrDefault(vicino);
                if (s == 1) return true;
                if (s == 0 && HaCiclo(vicino, adiacenza, stato)) return true;
            }
        }
        stato[nodo] = 2;
        return false;
    }

    // V16 — se aml.attivo, aml.campo_soggetto esiste come campo
    private static void ValidaV16(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, HashSet<string> nomiCampo, List<ErroreDefinizione> errori)
    {
        if (!d.Aml.Attivo)
            return;

        if (string.IsNullOrWhiteSpace(d.Aml.CampoSoggetto))
        {
            errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "aml"), "'aml.attivo' è true ma 'aml.campo_soggetto' non è specificato.", "V16"));
            return;
        }

        // P3: 'campo_soggetto' può essere uno o
        // più nomi di campo separati da virgola (es. "Nome, Cognome"), concatenati da ScreeningAmlTool
        // per comporre il nominativo completo — ognuno deve comunque esistere come campo reale.
        foreach (var nome in d.Aml.CampoSoggetto.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!nomiCampo.Contains(nome))
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "aml", "campo_soggetto"),
                    $"'aml.campo_soggetto' referenzia il campo '{nome}', che non esiste in nessun documento.", "V16"));
        }
    }

    // V17 — se giudice.attivo, la cartella giudice.rubrica esiste
    private static void ValidaV17(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, string? radiceRepo, List<ErroreDefinizione> errori)
    {
        if (!d.Giudice.Attivo)
            return;

        if (string.IsNullOrWhiteSpace(d.Giudice.Rubrica))
        {
            errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "giudice"), "'giudice.attivo' è true ma 'giudice.rubrica' non è specificato.", "V17"));
            return;
        }

        var percorso = radiceRepo is null ? d.Giudice.Rubrica : Path.Combine(radiceRepo, d.Giudice.Rubrica);
        if (!Directory.Exists(percorso))
            errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "giudice", "rubrica"),
                $"'giudice.rubrica' punta alla cartella '{d.Giudice.Rubrica}', che non esiste.", "V17"));
    }

    // V18 — se una pipeline[].capacita è aml/giudice ma la sezione è attivo: false → errore
    private static void ValidaV18(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Pipeline.Count; i++)
        {
            var nodo = d.Pipeline[i];
            if (nodo.Capacita == CapacitaValori.Aml && !d.Aml.Attivo)
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "pipeline", i),
                    $"Il nodo di pipeline '{nodo.Id}' ha capacita 'aml' ma 'aml.attivo' è false: non potrebbe mai avanzare.", "V18"));
            if (nodo.Capacita == CapacitaValori.Giudice && !d.Giudice.Attivo)
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "pipeline", i),
                    $"Il nodo di pipeline '{nodo.Id}' ha capacita 'giudice' ma 'giudice.attivo' è false: non potrebbe mai avanzare.", "V18"));
        }
    }

    // V25 — attendibilita.livello presente e valido; se 'verificato', rivisto_da e rivisto_il valorizzati
    // (istruttoria-libreria-prodotti-spec.md §4.2 regola 4). 'attendibilita' è sempre non-null dopo il
    // mapping (DefinizioneLoader.Mappa la costruisce con 'bozza' di default se assente dal YAML), quindi
    // qui si assume non-null — solo il livello può essere fuori vocabolario.
    private static void ValidaV25(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        var attendibilita = d.Attendibilita;
        if (attendibilita is null)
            return;

        if (!LivelloAttendibilitaValori.Tutte.Contains(attendibilita.Livello))
        {
            errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "attendibilita", "livello"),
                $"'attendibilita.livello' vale '{attendibilita.Livello}', non ammesso.", "V25"));
            return;
        }

        if (attendibilita.Livello == LivelloAttendibilitaValori.Verificato &&
            (string.IsNullOrWhiteSpace(attendibilita.RivistoDa) || string.IsNullOrWhiteSpace(attendibilita.RivistoIl)))
        {
            errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "attendibilita"),
                "'attendibilita.livello' è 'verificato' ma 'rivisto_da'/'rivisto_il' non sono valorizzati: non si sale a 'verificato' senza revisione umana registrata.", "V25"));
        }
    }

    // V26 — confronti[].tipo ∈ TipoConfrontoValori.Tutti (ConfrontoEngine.ValutaUno disattivava il
    // confronto in silenzio su un tipo sconosciuto — Tappa 1.4, ORDINE-LAVORO-PRODOTTO-CQS.md).
    private static void ValidaV26(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Confronti.Count; i++)
        {
            var tipo = d.Confronti[i].Tipo;
            if (!TipoConfrontoValori.Tutti.Contains(tipo))
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "confronti", i, "tipo"),
                    $"Il confronto '{d.Confronti[i].Id}' ha tipo '{tipo}', non ammesso.{SuggerisciVicino(tipo, TipoConfrontoValori.Tutti)}", "V26"));
        }
    }

    // V27 — validatori[].tipo ∈ TipoValidatoreValori.Tutti (ValidatoriFormali.Valida dichiarava
    // "formalmente valido" ogni valore con tipo sconosciuto — Tappa 1.4).
    private static void ValidaV27(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Validatori.Count; i++)
        {
            var tipo = d.Validatori[i].Tipo;
            if (!TipoValidatoreValori.Tutti.Contains(tipo))
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "validatori", i, "tipo"),
                    $"Il validatore sul campo '{d.Validatori[i].Campo}' ha tipo '{tipo}', non ammesso.{SuggerisciVicino(tipo, TipoValidatoreValori.Tutti)}", "V27"));
        }
    }

    // V28 — confronti[].normalizza[] ∈ NormalizzaValori.Tutti (ConfrontoEngine.NormalizzaUguaglianza
    // ignorava in silenzio un token sconosciuto — Tappa 1.4).
    private static void ValidaV28(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Confronti.Count; i++)
        {
            var normalizza = d.Confronti[i].Normalizza;
            if (normalizza is null)
                continue;
            for (var j = 0; j < normalizza.Count; j++)
            {
                var token = normalizza[j];
                if (!NormalizzaValori.Tutti.Contains(token))
                    errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "confronti", i, "normalizza", j),
                        $"Il confronto '{d.Confronti[i].Id}' ha un token 'normalizza' sconosciuto: '{token}'.{SuggerisciVicino(token, NormalizzaValori.Tutti)}", "V28"));
            }
        }
    }

    // V29 — confronti[].richiedi_documento esiste come documenti[].id (mirror di V8, che copre solo
    // .campo — un typo qui rendeva il confronto sempre 'violato', mai un errore di caricamento).
    private static void ValidaV29(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, HashSet<string> idDocumento, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Confronti.Count; i++)
        {
            var documentoId = d.Confronti[i].RichiediDocumento;
            if (documentoId is not null && !idDocumento.Contains(documentoId))
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "confronti", i, "richiedi_documento"),
                    $"Il confronto '{d.Confronti[i].Id}' referenzia il documento '{documentoId}', che non esiste.", "V29"));
        }
    }

    // V30 — calcoli[].motore ∈ MotoreCalcoloValori.Tutti (V11 verifica solo i requisiti condizionali
    // del motore dichiarato, mai l'appartenenza al vocabolario stesso — un motore scritto male usciva
    // dal ciclo di V11 senza errore, poi esplodeva con NotSupportedException a runtime — Tappa 1.4).
    private static void ValidaV30(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Calcoli.Count; i++)
        {
            var motore = d.Calcoli[i].Motore;
            if (!MotoreCalcoloValori.Tutti.Contains(motore))
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "calcoli", i, "motore"),
                    $"Il calcolo '{d.Calcoli[i].Id}' ha motore '{motore}', non ammesso.{SuggerisciVicino(motore, MotoreCalcoloValori.Tutti)}", "V30"));
        }
    }

    // V31 — ogni campi[].critico:true deve avere una descrizione non vuota (Tappa 2,
    // ORDINE-LAVORO-PRODOTTO-CQS.md, 2026-08-28). Un campo dichiarato critico ma senza descrizione è
    // un campo mai stato misurato — la descrizione non è documentazione, è ciò che permette al modello
    // di distinguerlo dai campi vicini con nome/valore simile (spec, stessa logica delle descrizioni
    // esistenti su NettoMensile/TfrMaturato/QuotaCedibile/RagioneSocialeDatore: sono state scritte solo
    // DOPO aver visto quei campi letti male — sono un registro di cicatrici, non un progetto). I 45
    // campi senza descrizione non sono più facili degli 11 che ce l'hanno: sono solo campi che non
    // hanno ancora fatto male a qualcuno abbastanza da essere notati.
    //
    // ECCEZIONI TEMPORANEE, NUMERATE (debito visibile, non invisibile — §1.4 dell'ordine di lavoro):
    // misurate sui 12 prodotti reali di data/definizioni/prodotti/ il 2026-08-28. cqs.yaml e
    // prestito-personale.yaml sono già a ZERO eccezioni (0/56 e 0/xx) — tutte le 57 voci sotto
    // appartengono ai 10 prodotti di riferimento (Blocco C.2, non ancora spostati in
    // data/definizioni/riferimento/). La lista deve scendere quando si scrive una descrizione, e
    // crescere SOLO se un nuovo campo critico entra in un documento del catalogo comune senza — mai
    // silenziosamente: se questo insieme cresce, deve crescere qui, con lo stesso commit che introduce
    // il campo.
    private static readonly IReadOnlySet<string> CampiCriticiSenzaDescrizioneEccezioniTemporanee = new HashSet<string>
    {
        "attestazione-isee.ValoreIsee",
        "attestazione-tfs-tfr.EnteODatoreCertificante", "attestazione-tfs-tfr.ImportoMaturatoLordo",
        "atto-delega-benestare.AccettazioneEspressaDatoreLavoro", "atto-delega-benestare.CessioneQuintoGiaInCorso",
        "atto-delega-benestare.IdentitaDelegante", "atto-delega-benestare.QuotaCedibileResiduaAttestata",
        "atto-delega-benestare.RagioneSocialeDelegato",
        "atto-provenienza-immobile.Acquirente", "atto-provenienza-immobile.Foglio",
        "atto-provenienza-immobile.IndirizzoImmobile", "atto-provenienza-immobile.NotaioRogante",
        "atto-provenienza-immobile.Particella", "atto-provenienza-immobile.PrezzoDichiarato",
        "bilancio-dichiarazione-redditi-impresa.FatturatoRicaviVendite", "bilancio-dichiarazione-redditi-impresa.PartitaIva",
        "bilancio-dichiarazione-redditi-impresa.RagioneSociale",
        "dichiarazione-redditi-pf.RedditoComplessivo",
        "dichiarazione-titolare-effettivo.CodiceFiscaleTitolareEffettivo", "dichiarazione-titolare-effettivo.DichiarazionePep",
        "dichiarazione-titolare-effettivo.NomeCognomeTitolareEffettivo",
        "disposizione-pagamento-creditori.Beneficiario", "disposizione-pagamento-creditori.IbanBeneficiario",
        "disposizione-pagamento-creditori.ImportoDisposizione", "disposizione-pagamento-creditori.Irrevocabile",
        "documento-sintesi-leasing.ImportoCanonePeriodico", "documento-sintesi-leasing.Locatario",
        "documento-sintesi-leasing.Locatore",
        "estratto-conto-aziendale.Iban", "estratto-conto-aziendale.RagioneSocialeIntestataria",
        "fideiussione-garanzia-personale.CodiceFiscaleGarante", "fideiussione-garanzia-personale.ImportoMassimoGarantito",
        "fideiussione-garanzia-personale.NomeCognomeGarante",
        "libretto-circolazione.IntestatarioProprietario", "libretto-circolazione.NumeroTelaio", "libretto-circolazione.Targa",
        "perizia-immobiliare.IndirizzoImmobile",
        "piano-impresa.DescrizioneAttivita", "piano-impresa.FabbisognoFinanziario",
        "pies-mutuo.Finanziatore", "pies-mutuo.ImportoRata", "pies-mutuo.ImportoTotaleCredito",
        "preventivo-bene-servizio.DescrizioneBeneServizio", "preventivo-bene-servizio.ImportoBeneServizio",
        "preventivo-bene-servizio.RagioneSocialeVenditore",
        "preventivo-veicolo.ImportoDaFinanziare", "preventivo-veicolo.NumeroTelaio",
        "preventivo-veicolo.RagioneSocialeVenditore", "preventivo-veicolo.Targa",
        "richiesta-attivazione-carta-revolving.ImportoFidoRichiesto",
        "scheda-tutoraggio-microcredito.NominativoTutor",
        "visura-camerale.LegaleRappresentante", "visura-camerale.PartitaIva", "visura-camerale.RagioneSociale",
        "visura-catastale.Foglio", "visura-catastale.Intestatari", "visura-catastale.Particella",
    };

    private static void ValidaV31(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Documenti.Count; i++)
        {
            var documento = d.Documenti[i];
            var campi = documento.Campi;
            for (var j = 0; j < campi.Count; j++)
            {
                var campo = campi[j];
                if (!campo.Critico || !string.IsNullOrWhiteSpace(campo.Descrizione))
                    continue;
                if (CampiCriticiSenzaDescrizioneEccezioniTemporanee.Contains($"{documento.Id}.{campo.Nome}"))
                    continue;

                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "documenti", i, "campi", j),
                    $"Il campo '{campo.Nome}' del documento '{documento.Id}' è critico ma non ha 'descrizione': un campo critico senza descrizione è un candidato a essere letto male in silenzio.", "V31"));
            }
        }
    }

    // V32 — giudice.gravita è attenzione o informativa, mai bloccante
    private static void ValidaV32(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        if (d.Giudice.Gravita is GravitaValori.Attenzione or GravitaValori.Informativa)
            return;

        errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "giudice", "gravita"),
            $"'giudice.gravita' vale '{d.Giudice.Gravita}', non ammessa: il giudice AI può solo segnalare " +
            "('attenzione') o informare ('informativa'), mai bloccare l'esito.", "V32"));
    }

    // V33 — confronti[].famiglia ∈ FamigliaConfrontoValori.Tutte quando dichiarata (Punto 3,
    // ORDINE-LAVORO-PRODOTTO-CQS.md, 31 agosto 2026): decide il titolo che un confronto violato
    // bloccante produce — un valore fuori vocabolario ricadrebbe altrimenti sul default silenzioso di
    // FamigliaConfrontoValori.DiConfronto, indistinguibile da "famiglia non dichiarata".
    private static void ValidaV33(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Confronti.Count; i++)
        {
            var famiglia = d.Confronti[i].Famiglia;
            if (famiglia is not null && !FamigliaConfrontoValori.Tutte.Contains(famiglia))
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "confronti", i, "famiglia"),
                    $"Il confronto '{d.Confronti[i].Id}' ha 'famiglia' non ammessa: '{famiglia}'.{SuggerisciVicino(famiglia, FamigliaConfrontoValori.Tutte)}", "V33"));
        }
    }

    // CRITERIO per applica_per_variante — quando è legittimo, quando NO (Punto 3,
    // ORDINE-LAVORO-PRODOTTO-CQS.md, 31 agosto 2026, scritto dopo la scoperta che 4 regole D1.3 erano
    // da sempre "indeterminato" su ogni pratica pensionato, senza che nessuno se ne accorgesse — il
    // meccanismo esisteva già, mancava solo il criterio scritto):
    //
    //   SI guarda per variante SOLO quando il CONCETTO non esiste per quella platea — non un documento
    //   che capita di non esserci, una GRANDEZZA che per quella platea non si pone. RetribuzioneLorda/
    //   DataAssunzione/TfrMaturato/NumeroMensilita sono concetti del rapporto di lavoro: un pensionato
    //   non ha un'assunzione, non matura TFR — non è un dato mancante, è una domanda che non esiste per
    //   quella platea, verificabile a monte guardando la checklist (nessun documento di quella variante
    //   dichiara mai quel campo).
    //
    //   MAI perché un dato capita di mancare pur restando applicabile — un campo che UNA pratica non
    //   riesce a leggere (estrazione fallita, foto illeggibile, campo non compilato) su una regola che
    //   si applica DEVE restare "indeterminato"/"Non valutabile" e visibile: è il segnale che fa il suo
    //   lavoro (vedi la tabella guardia×gravità sopra). Il riflesso facile davanti a un "Non valutabile"
    //   è metterci sopra una guardia — è il modo più elegante per reintrodurre esattamente il silenzio
    //   appena tolto da questo stesso meccanismo. `applica_per_variante` non è un interruttore per far
    //   sparire fastidi: prima di aggiungerlo a un confronto, verificare che il concetto sia
    //   strutturalmente assente per quella platea (nessun documento della sua checklist lo dichiara mai),
    //   non solo che il valore capiti spesso a mancare sul corpus disponibile oggi.
    //
    // V34 — confronti[].applica_per_variante, quando dichiarata, copre ESATTAMENTE varianti[].id — non
    // un sottoinsieme (a differenza di V6/checklist.per_variante, dove un'assenza è un default valido
    // "nessun documento extra"): qui l'esaustività è il punto. Una chiave mancante o in eccesso sono
    // entrambe un errore di caricamento — è ciò che rende vera la garanzia "una variante aggiunta senza
    // decidere il requisito fa fallire il caricamento": il giorno in cui varianti[] cresce, l'insieme
    // atteso da questa regola cambia, e ogni confronto con applica_per_variante non aggiornato smette di
    // caricare l'intero prodotto — rumorosamente, non in silenzio su una pratica futura.
    private static void ValidaV34(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, HashSet<string> idVariante, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Confronti.Count; i++)
        {
            var mappa = d.Confronti[i].ApplicaPerVariante;
            if (mappa is null || mappa.Count == 0)
                continue;

            var pos = NodoYaml.Posizione(radice, "confronti", i, "applica_per_variante");
            var mancanti = idVariante.Where(v => !mappa.ContainsKey(v)).OrderBy(v => v, StringComparer.Ordinal).ToList();
            var sconosciute = mappa.Keys.Where(v => !idVariante.Contains(v)).OrderBy(v => v, StringComparer.Ordinal).ToList();

            if (mancanti.Count > 0)
                errori.Add(Crea(nomeFile, pos,
                    $"Il confronto '{d.Confronti[i].Id}' ha 'applica_per_variante' ma non decide per: {string.Join(", ", mancanti)}. " +
                    "Deve coprire esattamente tutte le varianti dichiarate, mai un sottoinsieme.", "V34"));
            if (sconosciute.Count > 0)
                errori.Add(Crea(nomeFile, pos,
                    $"Il confronto '{d.Confronti[i].Id}' ha 'applica_per_variante' con voci per varianti inesistenti: {string.Join(", ", sconosciute)}.", "V34"));
        }
    }

    // V35 — confronti[].quando non può nominare 'variante': applica_per_variante (V34) è l'unico modo
    // ammesso per limitare un confronto per variante, esaustivo e validato al caricamento. Un'espressione
    // booleana su 'variante' (positiva o negativa) risolve sempre a vero/falso anche per una variante
    // mai vista — non può mai far fallire il caricamento quando la variante cambia, il difetto opposto
    // che applica_per_variante è stato introdotto per chiudere. Due modi per esprimere la stessa cosa in
    // un linguaggio di configurazione divergono col tempo — un concetto, un posto solo.
    private static void ValidaV35(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Confronti.Count; i++)
        {
            var quando = d.Confronti[i].Quando;
            if (quando is not { Length: > 0 })
                continue;

            IReadOnlyList<Token> token;
            try
            {
                token = Tokenizer.Tokenizza(quando);
            }
            catch (ErroreLessicaleException)
            {
                continue; // V9 segnala già l'espressione non valida — non duplicare l'errore qui.
            }

            if (token.Any(t => t.Tipo == TipoToken.Identificatore && t.Testo == "variante"))
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "confronti", i, "quando"),
                    $"Il confronto '{d.Confronti[i].Id}' ha 'quando' che nomina 'variante': non ammesso. " +
                    "Usa 'applica_per_variante' per limitare un confronto per variante — è l'unico modo ammesso, esaustivo e validato al caricamento.", "V35"));
        }
    }

    /// <summary>
    /// " Forse intendevi 'x'?" quando un valore fuori vocabolario è abbastanza vicino (distanza di
    /// Levenshtein ≤ 2, stesso ordine di grandezza di un refuso a singolo carattere) a uno ammesso —
    /// stringa vuota altrimenti. Condiviso da V26-V28/V30 (Tappa 1.4, ORDINE-LAVORO-PRODOTTO-CQS.md,
    /// "il valore ammesso più vicino nel messaggio").
    /// </summary>
    private static string SuggerisciVicino(string valore, IReadOnlySet<string> ammessi)
    {
        var vicino = ammessi
            .Select(a => (Valore: a, Distanza: DistanzaLevenshtein(valore, a)))
            .Where(v => v.Distanza <= 2)
            .OrderBy(v => v.Distanza)
            .Select(v => v.Valore)
            .FirstOrDefault();
        return vicino is null ? "" : $" Forse intendevi '{vicino}'?";
    }

    private static int DistanzaLevenshtein(string a, string b)
    {
        var righe = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) righe[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) righe[0, j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var costo = a[i - 1] == b[j - 1] ? 0 : 1;
                righe[i, j] = Math.Min(Math.Min(righe[i - 1, j] + 1, righe[i, j - 1] + 1), righe[i - 1, j - 1] + costo);
            }
        }
        return righe[a.Length, b.Length];
    }

    // V36 — output[].id unico, ^[a-z0-9-]{2,40}$; motore ∈ MotoreCalcoloValori.Tutti (D4, ordine di
    // lavoro Demo 1 §4.5 — stesso formato id di V2/gemella di V30 per l'appartenenza al vocabolario).
    private static void ValidaV40(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        var idVisti = new HashSet<string>();
        for (var i = 0; i < d.Output.Count; i++)
        {
            var output = d.Output[i];
            var posId = NodoYaml.Posizione(radice, "output", i, "id");
            if (!IdDefinizioneRegex.IsMatch(output.Id))
                errori.Add(Crea(nomeFile, posId, $"L'id dell'output '{output.Id}' non è valido: deve rispettare il formato '^[a-z0-9-]{{2,40}}$'.", "V40"));
            if (!idVisti.Add(output.Id))
                errori.Add(Crea(nomeFile, posId, $"L'id dell'output '{output.Id}' è duplicato.", "V40"));

            if (!MotoreCalcoloValori.Tutti.Contains(output.Motore))
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "output", i, "motore"),
                    $"L'output '{output.Id}' ha motore '{output.Motore}', non ammesso.{SuggerisciVicino(output.Motore, MotoreCalcoloValori.Tutti)}", "V40"));
        }
    }

    // V37 — output[].motore 'csharp' ⇒ riferimento presente e risolvibile a un tipo che implementa
    // IGeneratoreDocumento (gemella di V11 — stessa sanity-check per riflessione una tantum a
    // validazione: la risoluzione reale a runtime resta indicizzata per stringa nella composition
    // root, mai per riflessione, vedi CLAUDE.md radice).
    private static void ValidaV41(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        for (var i = 0; i < d.Output.Count; i++)
        {
            var output = d.Output[i];
            if (output.Motore != MotoreCalcoloValori.CSharp)
                continue;

            var pos = NodoYaml.Posizione(radice, "output", i, "riferimento");
            if (string.IsNullOrWhiteSpace(output.Riferimento))
            {
                errori.Add(Crea(nomeFile, pos, $"L'output '{output.Id}' ha motore 'csharp' ma non specifica 'riferimento'.", "V41"));
                continue;
            }

            Type? tipo;
            try
            {
                tipo = Type.GetType(output.Riferimento, throwOnError: false);
            }
            catch (Exception ex) when (ex is ArgumentException or FileLoadException or BadImageFormatException)
            {
                tipo = null;
            }

            if (tipo is null)
                errori.Add(Crea(nomeFile, pos, $"L'output '{output.Id}' referenzia il tipo '{output.Riferimento}', che non è stato trovato.", "V41"));
            else if (!typeof(IGeneratoreDocumento).IsAssignableFrom(tipo))
                errori.Add(Crea(nomeFile, pos, $"L'output '{output.Id}' referenzia il tipo '{output.Riferimento}', che non implementa IGeneratoreDocumento.", "V41"));
        }
    }

    // V38 — ogni identificatore usato in output[].campi esiste come campi[].nome, variabile di
    // contesto o uscita di un calcoli[] (gemella di V9/V10 — stesso insieme di identificatori
    // ammessi di V9, più gli id dei calcoli[] dichiarati: per il motore 'espressione' l'uscita è
    // sempre l'id del calcolo, vedi CalcoloRunner.EseguiEspressione).
    private static void ValidaV42(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, HashSet<string> nomiCampo, List<ErroreDefinizione> errori)
    {
        var idCalcoli = d.Calcoli.Select(c => c.Id).Where(id => id.Length > 0).ToHashSet();

        for (var i = 0; i < d.Output.Count; i++)
        {
            var output = d.Output[i];
            foreach (var (nomeLogico, identificatore) in output.Campi)
            {
                if (nomiCampo.Contains(identificatore) || VocabolarioEspressioni.VariabiliContesto.Contains(identificatore) || idCalcoli.Contains(identificatore))
                    continue;

                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "output", i, "campi", nomeLogico),
                    $"L'output '{output.Id}' mappa '{nomeLogico}' all'identificatore '{identificatore}', che non è un campo, una variabile di contesto né l'uscita di un calcolo.", "V42"));
            }
        }
    }

    // V39 — un nodo di pipeline con capacita 'emissione' richiede almeno un output[] dichiarato, e
    // viceversa (gemella di V18: nessun nodo che non potrebbe mai avanzare, nessun output orfano).
    private static void ValidaV43(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        var haNodoEmissione = false;
        for (var i = 0; i < d.Pipeline.Count; i++)
        {
            var nodo = d.Pipeline[i];
            if (nodo.Capacita != CapacitaValori.Emissione)
                continue;

            haNodoEmissione = true;
            if (d.Output.Count == 0)
                errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "pipeline", i),
                    $"Il nodo di pipeline '{nodo.Id}' ha capacita 'emissione' ma nessun 'output[]' è dichiarato: non potrebbe mai avanzare.", "V43"));
        }

        if (d.Output.Count > 0 && !haNodoEmissione)
            errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "output"),
                "È dichiarato almeno un 'output[]' ma nessun nodo di pipeline ha capacita 'emissione': l'output non verrebbe mai generato.", "V43"));
    }

    // Punto 1, passo B — rifiuto immediato di
    // 'fermate:'. Verificato (non ipotizzato) prima di questa regola: nessun tool, nessun host, nessun
    // motore legge mai Fermata.Quando per decidere qualcosa a runtime, né Fermata.Domanda per porre una
    // domanda a qualcuno — 'fermate:' è dichiarata e VALIDATA sintatticamente (V9, sopra) ma mai
    // INTERPRETATA. Finché la configurazione la scrivevamo noi, una chiave morta era debito interno; da
    // quando esiste un file di policy che il CLIENTE compila, la stessa chiave morta è una trappola in
    // mano a chi paga — la scrive, si aspetta un comportamento (il meccanismo HIL dichiarativo, "fermati
    // e chiedi"), non succede niente, in silenzio. Il diritto all'intervento umano che questo blocco
    // dichiara di implementare è normato (art. 124-bis TUB, in vigore dal 20 novembre) — vedi
    // docs/plans/blocco-HIL-124bis.md, aperto insieme a questa regola: SOLO il problema, nessuna
    // soluzione progettata qui. Rifiutare ora, prima che un cliente reale si affidi a una dichiarazione
    // che non fa nulla, è la scelta esplicita dell'utente ("meglio una funzionalità in meno che
    // funziona, che una in più che a volte sbaglia").
    private static void ValidaV46(DefinizioneFascicolo d, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> errori)
    {
        if (d.Fermate.Count > 0)
            errori.Add(Crea(nomeFile, NodoYaml.Posizione(radice, "fermate"),
                "'fermate:' non è ammesso in questa versione del motore: la sezione è dichiarata e validata " +
                "sintatticamente ma nessun tool/host la interpreta mai a runtime (né 'quando' decide alcunché, " +
                "né 'domanda' viene mai posta a nessuno) — un blocco HIL dichiarativo che promette un " +
                "comportamento (fermarsi e chiedere) e non lo mantiene. Vedi docs/plans/blocco-HIL-124bis.md " +
                "per il problema (diritto all'intervento umano, art. 124-bis TUB) e la roadmap.", "V46"));
    }
}
