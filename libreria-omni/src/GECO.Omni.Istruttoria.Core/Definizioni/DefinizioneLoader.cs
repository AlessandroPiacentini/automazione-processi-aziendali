using GECO.Omni.Istruttoria.Core.Definizioni.Yaml;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace GECO.Omni.Istruttoria.Core.Definizioni;

/// <summary>Esito del caricamento di una definizione: il modello (best-effort, valorizzato anche se non valido) + l'esito di validazione.</summary>
public sealed record RisultatoCaricamento(DefinizioneFascicolo? Definizione, RisultatoValidazione Validazione);

/// <summary>
/// Carica una <see cref="DefinizioneFascicolo"/> da testo YAML (spec §3.1/§3.2): parsing con posizione
/// riga/colonna per gli errori di sintassi, risoluzione di <c>documenti[].usa</c> contro il catalogo
/// condiviso (<see cref="RisolutoreCatalogo"/>, regole V19-V22, `istruttoria-libreria-prodotti-spec.md`
/// §3), mappatura sul modello immutabile, poi validazione (<see cref="DefinizioneValidator"/>, regole
/// V1–V18). Non lancia mai per un YAML malformato o una definizione non valida — sempre
/// <see cref="ErroreDefinizione"/> con file/riga/colonna/messaggio in italiano (spec §3.4).
/// </summary>
public sealed class DefinizioneLoader
{
    private readonly IDeserializer _deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    /// <param name="yaml">Il testo YAML della definizione.</param>
    /// <param name="nomeFile">Il nome del file, riportato in ogni <see cref="ErroreDefinizione"/>.</param>
    /// <param name="idGiaCaricati">Gli id delle definizioni già caricate nella stessa sessione (regola V2, unicità fra i file), esclusa questa.</param>
    /// <param name="radiceRepo">Cartella base per risolvere <c>giudice.rubrica</c> (regola V17) quando è un percorso relativo.</param>
    /// <param name="catalogo">
    /// Il catalogo condiviso contro cui risolvere
    /// le voci <c>usa:</c> di <c>documenti:</c> (regole V19-V22). <c>null</c> se questa definizione non
    /// usa un catalogo — ogni voce <c>usa:</c> produce allora un errore "catalogo" invece di V19.
    /// </param>
    /// <param name="policyCliente">
    /// Punto Policy Cliente — la policy già
    /// caricata e validata (<see cref="PolicyClienteLoader"/>) contro cui risolvere
    /// <c>confronti[].tolleranza_relativa_policy</c>. <c>null</c> se questo caricamento non ha una
    /// policy disponibile: ogni confronto che referenzia una manopola produce allora un errore "policy"
    /// invece di risolvere in silenzio a un valore qualunque.
    /// </param>
    public RisultatoCaricamento CaricaDaTesto(
        string yaml, string nomeFile, IReadOnlyCollection<string>? idGiaCaricati = null, string? radiceRepo = null,
        Catalogo? catalogo = null, PolicyClienteRisolta? policyCliente = null)
    {
        YamlMappingNode? radice;
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            radice = stream.Documents.Count > 0 ? stream.Documents[0].RootNode as YamlMappingNode : null;
        }
        catch (YamlException ex)
        {
            return ErroreSintassi(nomeFile, ex);
        }

        if (radice is null)
        {
            var errore = new ErroreDefinizione(nomeFile, 1, 1, "Il file è vuoto o non contiene una mappa YAML.", "sintassi");
            return new RisultatoCaricamento(null, new RisultatoValidazione(false, [errore]));
        }

        DefinizioneYamlDto dto;
        try
        {
            dto = _deserializer.Deserialize<DefinizioneYamlDto>(yaml) ?? new DefinizioneYamlDto();
        }
        catch (YamlException ex)
        {
            return ErroreSintassi(nomeFile, ex);
        }

        var (documentiRisolti, erroriRisoluzione) = RisolutoreCatalogo.Risolvi(dto.Documenti, catalogo, radice, nomeFile);
        var policyClienteProdotto = (dto.PolicyCliente ?? []).Select(CatalogoLoader.MappaManopola).ToList();
        var erroriPolicy = new List<ErroreDefinizione>();
        var confrontiRisolti = RisolviConfronti(dto.Confronti ?? [], policyCliente, radice, nomeFile, erroriPolicy);
        var calcoliRisolti = RisolviCalcoli(dto.Calcoli ?? [], policyCliente, radice, nomeFile, erroriPolicy);
        var outputRisolto = MappaOutput(dto.Output ?? []);
        var stimaManualeRisolta = RisolviStimaManuale(dto.StimaManuale, policyCliente, radice, nomeFile, erroriPolicy);
        var definizione = Mappa(dto, documentiRisolti, catalogo?.ConcettiCanonici ?? [], policyClienteProdotto, confrontiRisolti, calcoliRisolti, outputRisolto, stimaManualeRisolta);
        var validazione = DefinizioneValidator.Valida(definizione, radice, nomeFile, idGiaCaricati ?? [], radiceRepo);

        // Gli errori di risoluzione (V19-V22, o "catalogo" se il catalogo condiviso non è caricabile) e
        // quelli di policy (tolleranza_relativa_policy non risolvibile) vengono prima di quelli di
        // validazione — non sostituiscono RisultatoValidazione.Successo se vuoti, per non forzare
        // Valida=false quando né la risoluzione né la policy hanno nulla da segnalare.
        var erroriExtra = erroriRisoluzione.Concat(erroriPolicy).ToList();
        if (erroriExtra.Count > 0)
            validazione = new RisultatoValidazione(false, [.. erroriExtra, .. validazione.Errori]);

        return new RisultatoCaricamento(definizione, validazione);
    }

    /// <summary>
    /// Punto Policy Cliente (31 agosto 2026): estrae SOLO le manopole di prodotto (<c>policy_cliente:</c>)
    /// da un testo YAML di prodotto, senza risolvere il resto della definizione — serve al chiamante
    /// (host/test) per assemblare l'elenco di manopole ammesse (comuni + di prodotto) PRIMA di caricare
    /// il file di policy del cliente, che a sua volta serve per il caricamento pieno via
    /// <see cref="CaricaDaTesto"/>. Non solleva mai per un YAML malformato — lista vuota in quel caso,
    /// lo stesso errore di sintassi emerge comunque dal caricamento pieno successivo.
    /// </summary>
    public IReadOnlyList<ManopolaPolicy> EstraiManopolePolicyProdotto(string yaml)
    {
        try
        {
            var dto = _deserializer.Deserialize<DefinizioneYamlDto>(yaml);
            return (dto?.PolicyCliente ?? []).Select(CatalogoLoader.MappaManopola).ToList();
        }
        catch (YamlException)
        {
            return [];
        }
    }

    // Punto Policy Cliente (31 agosto 2026): per ogni confronto tipo 'tolleranza', ESATTAMENTE una fra
    // 'tolleranza_relativa' (letterale) e 'tolleranza_relativa_policy' (nome di manopola) — mai
    // entrambe, mai nessuna delle due (V36, verificato sul DTO grezzo perché dopo il baking sotto le
    // due forme non sono più distinguibili solo guardando il valore finale). Quando è dichiarata una
    // policy, il valore viene risolto e "bakeato" QUI, una volta sola al caricamento — ConfrontoEngine
    // resta puro, vede solo un numero già deciso, mai sa che la policy esiste.
    private static List<Confronto> RisolviConfronti(List<ConfrontoYamlDto> confronti, PolicyClienteRisolta? policyCliente, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> erroriPolicy)
    {
        var risultato = new List<Confronto>(confronti.Count);
        for (var i = 0; i < confronti.Count; i++)
        {
            var c = confronti[i];
            var tolleranza = c.TolleranzaRelativa;

            if (c.Tipo == TipoConfrontoValori.Tolleranza)
            {
                var haLetterale = c.TolleranzaRelativa is not null;
                var haPolicy = c.TolleranzaRelativaPolicy is { Length: > 0 };
                if (haLetterale == haPolicy) // entrambe o nessuna
                {
                    var pos = NodoYaml.Posizione(radice, "confronti", i, "tolleranza_relativa");
                    erroriPolicy.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna,
                        haLetterale
                            ? $"Il confronto '{c.Id}' dichiara sia 'tolleranza_relativa' sia 'tolleranza_relativa_policy' — esattamente una delle due."
                            : $"Il confronto '{c.Id}' di tipo 'tolleranza' non dichiara né 'tolleranza_relativa' né 'tolleranza_relativa_policy' — un confronto senza tolleranza dichiarata è un errore di scrittura, non un caso da riempire con un default.",
                        "V36"));
                }
                else if (haPolicy)
                {
                    var pos = NodoYaml.Posizione(radice, "confronti", i, "tolleranza_relativa_policy");
                    if (policyCliente is null)
                        erroriPolicy.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna,
                            $"Il confronto '{c.Id}' referenzia la manopola di policy '{c.TolleranzaRelativaPolicy}', ma nessuna policy cliente è stata caricata per questa definizione.", "V37"));
                    else if (!policyCliente.Valori.TryGetValue(c.TolleranzaRelativaPolicy!, out var valore))
                        erroriPolicy.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna,
                            $"Il confronto '{c.Id}' referenzia la manopola di policy '{c.TolleranzaRelativaPolicy}', assente dalla policy '{policyCliente.Prodotto}' versione '{policyCliente.Versione}'.", "V37"));
                    else
                        tolleranza = (double)valore;
                }
            }

            risultato.Add(new Confronto(
                c.Id ?? "", c.Nome ?? "", c.Tipo ?? "", c.Campo, tolleranza, c.Normalizza, c.Espressione,
                c.RichiediDocumento, c.Quando, c.Gravita ?? "", c.Spiegazione, c.Famiglia, c.ApplicaPerVariante,
                c.TolleranzaRelativaPolicy, c.Gruppo));
        }
        return risultato;
    }

    // Punto Policy Cliente, Tappa B gruppo 1: stesso
    // idioma di RisolviConfronti, applicato a 'calcoli[].parametri' — un dizionario libero, quindi qui
    // la corrispondenza è per CHIAVE (una chiave in 'parametri_policy' referenzia una manopola), non per
    // campo dedicato. V38 (collisione): la stessa chiave non può comparire sia in 'parametri' sia in
    // 'parametri_policy' — ambiguo su quale dei due vince, un errore di scrittura, non un caso da
    // risolvere con una precedenza implicita. V39 (risoluzione): una chiave in 'parametri_policy' deve
    // risolvere contro una policy cliente fornita e valida — stessa disciplina "fallire rumorosamente"
    // di V37. Il valore risolto è "bakeato" direttamente nel dizionario Parametri finale — CalcoloRunner/
    // QuotaCedibileCalcoloDominio restano ignari che la policy esista, vedono solo un valore già deciso.
    private static List<CalcoloConfig> RisolviCalcoli(List<CalcoloYamlDto> calcoli, PolicyClienteRisolta? policyCliente, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> erroriPolicy)
    {
        var risultato = new List<CalcoloConfig>(calcoli.Count);
        for (var i = 0; i < calcoli.Count; i++)
        {
            var c = calcoli[i];
            var parametriLetterali = c.Parametri ?? new Dictionary<string, object>();
            var parametriFinali = parametriLetterali.ToDictionary(kv => kv.Key, kv => (object?)kv.Value);

            foreach (var (chiave, manopola) in c.ParametriPolicy ?? new Dictionary<string, string>())
            {
                var pos = NodoYaml.Posizione(radice, "calcoli", i, "parametri_policy", chiave);
                if (parametriLetterali.ContainsKey(chiave))
                {
                    erroriPolicy.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna,
                        $"Il calcolo '{c.Id}' dichiara la chiave '{chiave}' sia in 'parametri' sia in 'parametri_policy' — esattamente una delle due, ambiguo quale vince.", "V38"));
                }
                else if (policyCliente is null)
                {
                    erroriPolicy.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna,
                        $"Il calcolo '{c.Id}' referenzia la manopola di policy '{manopola}' per la chiave '{chiave}', ma nessuna policy cliente è stata caricata per questa definizione.", "V39"));
                }
                else if (!policyCliente.Valori.TryGetValue(manopola, out var valore))
                {
                    erroriPolicy.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna,
                        $"Il calcolo '{c.Id}' referenzia la manopola di policy '{manopola}' per la chiave '{chiave}', assente dalla policy '{policyCliente.Prodotto}' versione '{policyCliente.Versione}'.", "V39"));
                }
                else
                {
                    parametriFinali[chiave] = valore;
                }
            }

            risultato.Add(new CalcoloConfig(
                c.Id ?? "", c.Nome ?? "", c.Motore ?? "", c.Riferimento, c.Input ?? [],
                parametriFinali, c.MostraPassaggi, c.Espressione));
        }
        return risultato;
    }

    // Punto 1, passo B: stesso idioma esatto di
    // RisolviConfronti (V36/V37), applicato a 'stima_manuale.minuti_per_pratica' — decisione
    // dell'utente: "il tempo medio a pratica lo dichiara chi lo conosce, non noi". 'stima_manuale:'
    // resta un blocco interamente opzionale (assente => StimaManuale(0, "", null), comportamento
    // invariato per un prodotto che non lo dichiara) — ma SE dichiarato, esattamente uno fra
    // 'minuti_per_pratica' (letterale) e 'minuti_per_pratica_policy' (manopola) è richiesto, mai un
    // default silenzioso su un numero che il prodotto non conosce davvero (V44); una policy referenziata
    // deve risolvere contro una policy cliente fornita e valida (V45, stessa disciplina di V37).
    private static StimaManuale RisolviStimaManuale(StimaManualeYamlDto? dto, PolicyClienteRisolta? policyCliente, YamlMappingNode radice, string nomeFile, List<ErroreDefinizione> erroriPolicy)
    {
        if (dto is null)
            return new StimaManuale(0, "");

        var minuti = dto.MinutiPerPratica ?? 0;
        var haLetterale = dto.MinutiPerPratica is not null;
        var haPolicy = dto.MinutiPerPraticaPolicy is { Length: > 0 };

        if (haLetterale == haPolicy) // entrambe o nessuna
        {
            var pos = NodoYaml.Posizione(radice, "stima_manuale", "minuti_per_pratica");
            erroriPolicy.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna,
                haLetterale
                    ? "'stima_manuale' dichiara sia 'minuti_per_pratica' sia 'minuti_per_pratica_policy' — esattamente una delle due."
                    : "'stima_manuale' non dichiara né 'minuti_per_pratica' né 'minuti_per_pratica_policy' — un blocco dichiarato senza un tempo è un errore di scrittura, non un caso da riempire con un default.",
                "V44"));
        }
        else if (haPolicy)
        {
            var pos = NodoYaml.Posizione(radice, "stima_manuale", "minuti_per_pratica_policy");
            if (policyCliente is null)
                erroriPolicy.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna,
                    $"'stima_manuale' referenzia la manopola di policy '{dto.MinutiPerPraticaPolicy}', ma nessuna policy cliente è stata caricata per questa definizione.", "V45"));
            else if (!policyCliente.Valori.TryGetValue(dto.MinutiPerPraticaPolicy!, out var valore))
                erroriPolicy.Add(new ErroreDefinizione(nomeFile, pos.Riga, pos.Colonna,
                    $"'stima_manuale' referenzia la manopola di policy '{dto.MinutiPerPraticaPolicy}', assente dalla policy '{policyCliente.Prodotto}' versione '{policyCliente.Versione}'.", "V45"));
            else
                minuti = (int)valore;
        }

        return new StimaManuale(minuti, dto.Fonte ?? "", dto.MinutiPerPraticaPolicy);
    }

    // D4: mappatura diretta, nessuna risoluzione
    // di policy (a differenza di RisolviConfronti/RisolviCalcoli) — 'output[].parametri' è statico per
    // costruzione della spec, nessun caso d'uso per una manopola di policy qui oggi.
    private static List<OutputConfig> MappaOutput(List<OutputYamlDto> output) =>
        output.Select(o => new OutputConfig(
            o.Id ?? "", o.Nome ?? "", o.Motore ?? "", o.Riferimento,
            o.Campi ?? new Dictionary<string, string>(),
            (o.Parametri ?? new Dictionary<string, object>()).ToDictionary(kv => kv.Key, kv => (object?)kv.Value)))
        .ToList();

    private static RisultatoCaricamento ErroreSintassi(string nomeFile, YamlException ex)
    {
        var errore = new ErroreDefinizione(nomeFile, (int)ex.Start.Line, (int)ex.Start.Column, $"YAML non valido: {ex.Message}", "sintassi");
        return new RisultatoCaricamento(null, new RisultatoValidazione(false, [errore]));
    }

    private static DefinizioneFascicolo Mappa(
        DefinizioneYamlDto dto, IReadOnlyList<DocumentoDefinito> documenti, IReadOnlyList<ConcettoCanonico> concettiCanonici,
        IReadOnlyList<ManopolaPolicy> policyClienteProdotto, IReadOnlyList<Confronto> confrontiRisolti, IReadOnlyList<CalcoloConfig> calcoliRisolti,
        IReadOnlyList<OutputConfig> outputRisolto, StimaManuale stimaManualeRisolta) => new(
        Schema: dto.Schema,
        Id: dto.Id ?? "",
        Nome: dto.Nome ?? "",
        Descrizione: dto.Descrizione ?? "",
        Varianti: (dto.Varianti ?? []).Select(v => new Variante(v.Id ?? "", v.Nome ?? "", v.Predefinita)).ToList(),
        Documenti: documenti,
        Checklist: MappaChecklist(dto.Checklist),
        DeduzioneVariante: dto.DeduzioneVariante is null
            ? null
            : new DeduzioneVariante(
                (dto.DeduzioneVariante.Regole ?? []).Select(r => new RegolaDeduzione(r.SePresente ?? "", r.Allora ?? "")).ToList(),
                dto.DeduzioneVariante.Predefinita ?? ""),
        Validatori: (dto.Validatori ?? []).Select(v => new ValidatoreFormale(v.Campo ?? "", v.Tipo ?? "", v.Gravita ?? "")).ToList(),
        Confronti: confrontiRisolti,
        EsclusiDaConfrontoAutomatico: dto.EsclusiDaConfrontoAutomatico ?? [],
        Aml: dto.Aml is null ? new AmlConfig(false, null) : new AmlConfig(dto.Aml.Attivo, dto.Aml.CampoSoggetto),
        Calcoli: calcoliRisolti,
        Fermate: (dto.Fermate ?? []).Select(f => new Fermata(f.Id ?? "", f.Quando ?? "", f.Domanda, f.Dopo)).ToList(),
        Pipeline: (dto.Pipeline ?? []).Select(p => new PipelineNodo(p.Id ?? "", p.Nome ?? "", p.Capacita ?? "", p.Nota)).ToList(),
        Giudice: dto.Giudice is null
            ? new GiudiceConfig(null, false)
            : new GiudiceConfig(dto.Giudice.Rubrica, dto.Giudice.Attivo, dto.Giudice.Gravita ?? GravitaValori.Attenzione),
        StimaManuale: stimaManualeRisolta,
        // Assente => Bozza, mai un errore per omissione (istruttoria-libreria-prodotti-spec.md §4.2
        // regola 1: 'bozza' è il default per ogni prodotto nuovo).
        Attendibilita: new Attendibilita(
            dto.Attendibilita?.Livello ?? LivelloAttendibilitaValori.Bozza,
            dto.Attendibilita?.Fonti ?? [],
            dto.Attendibilita?.Note,
            dto.Attendibilita?.RivistoDa,
            dto.Attendibilita?.RivistoIl),
        Icona: dto.Icona ?? "doc",
        ConcettiCanonici: concettiCanonici,
        PolicyClienteProdotto: policyClienteProdotto,
        Output: outputRisolto);

    private static Checklist MappaChecklist(ChecklistYamlDto? c) => c is null
        ? new Checklist([], new Dictionary<string, IReadOnlyList<string>>())
        : new Checklist(
            c.Comuni ?? [],
            (c.PerVariante ?? new Dictionary<string, List<string>>()).ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value));
}
