namespace GECO.Omni.Istruttoria.Core.Definizioni.Yaml;

// DTO mutabili che rispecchiano esattamente la forma YAML (spec §3.2), deserializzati con
// YamlDotNet + UnderscoredNamingConvention (nome_file -> NomeFile). Mappati sui record immutabili
// di Istruttoria.Abstractions da DefinizioneLoader.Mappa — mai esposti fuori da questo namespace:
// i record immutabili sono l'unico modello che il resto del motore conosce.

internal sealed class DefinizioneYamlDto
{
    public int Schema { get; set; }
    public string? Id { get; set; }
    public string? Nome { get; set; }
    public string? Descrizione { get; set; }

    // istruttoria-libreria-prodotti-spec.md §5.1: icona del prodotto nel selettore (S1) — vocabolario
    // libero, stessa chiave 'icona' dei documenti; "doc" se assente.
    public string? Icona { get; set; }

    // istruttoria-libreria-prodotti-spec.md §3.1: percorso del catalogo condiviso, informativo — la
    // risoluzione di 'usa:' usa sempre il catalogo iniettato nel loader (FileSystemDefinizioneStore),
    // mai questo valore come path da aprire (il loader resta text-in-only per design).
    public string? Catalogo { get; set; }

    public List<VarianteYamlDto>? Varianti { get; set; }

    // istruttoria-libreria-prodotti-spec.md §3.1: ogni voce è o un riferimento 'usa:' al catalogo o un
    // documento inline (id:+campi:, come lo schema originale) — vedi DocumentoRifYamlDto.
    public List<DocumentoRifYamlDto>? Documenti { get; set; }
    public ChecklistYamlDto? Checklist { get; set; }
    public DeduzioneVarianteYamlDto? DeduzioneVariante { get; set; }
    public List<ValidatoreYamlDto>? Validatori { get; set; }
    public List<ConfrontoYamlDto>? Confronti { get; set; }
    public List<string>? EsclusiDaConfrontoAutomatico { get; set; }
    public AmlYamlDto? Aml { get; set; }
    public List<CalcoloYamlDto>? Calcoli { get; set; }

    // D4: documenti di uscita dichiarati.
    public List<OutputYamlDto>? Output { get; set; }

    public List<FermataYamlDto>? Fermate { get; set; }
    public List<PipelineNodoYamlDto>? Pipeline { get; set; }
    public GiudiceYamlDto? Giudice { get; set; }
    public StimaManualeYamlDto? StimaManuale { get; set; }
    public List<ManopolaPolicyYamlDto>? PolicyCliente { get; set; }

    // istruttoria-libreria-prodotti-spec.md §4.2 — assente sul YAML => Bozza (mai un errore), vedi
    // DefinizioneLoader.Mappa.
    public AttendibilitaYamlDto? Attendibilita { get; set; }
}

internal sealed class AttendibilitaYamlDto
{
    public string? Livello { get; set; }
    public List<string>? Fonti { get; set; }
    public string? Note { get; set; }
    public string? RivistoDa { get; set; }
    public string? RivistoIl { get; set; }
}

internal sealed class VarianteYamlDto
{
    public string? Id { get; set; }
    public string? Nome { get; set; }
    public bool Predefinita { get; set; }
}

internal sealed class RiconoscimentoYamlDto
{
    public List<string>? AliasNomeFile { get; set; }
    public string? IndiziContenuto { get; set; }
}

internal sealed class CampoYamlDto
{
    public string? Id { get; set; }
    public string? Nome { get; set; }
    public string? Tipo { get; set; }
    public bool Obbligatorio { get; set; }
    public bool Critico { get; set; }
    public string? Descrizione { get; set; }
    public string? Periodo { get; set; }
    public string? Gravita { get; set; }
}

// Forma di un documento nel catalogo condiviso (istruttoria-libreria-prodotti-spec.md §2.1) — anche
// riusata, invariata, per un documento inline in DocumentoRifYamlDto.
internal sealed class DocumentoYamlDto
{
    public string? Id { get; set; }
    public string? Nome { get; set; }
    public string? Icona { get; set; }
    public string? Famiglia { get; set; }
    public RiconoscimentoYamlDto? Riconoscimento { get; set; }
    public List<CampoYamlDto>? Campi { get; set; }
}

// istruttoria-libreria-prodotti-spec.md §2.1: il catalogo condiviso, mappa solo 'documenti' — nessuna
// delle sezioni specifiche di prodotto (varianti, checklist, confronti, calcoli, pipeline...).
// Punto 3: 'concetti_canonici' aggiunto — è un fatto
// sui documenti del catalogo (quali campi di quali documenti rappresentano lo stesso fatto reale), non
// su un prodotto specifico.
internal sealed class CatalogoYamlDto
{
    public int Schema { get; set; }
    public string? Tipo { get; set; }
    public List<DocumentoYamlDto>? Documenti { get; set; }
    public List<ConcettoCanonicoYamlDto>? ConcettiCanonici { get; set; }
    public List<ManopolaPolicyYamlDto>? PolicyClienteComune { get; set; }
}

// Punto Policy Cliente: una manopola dichiarata dal
// PRODOTTO (qui, o dentro un prodotto specifico — vedi ConfrontoYamlDto/DefinizioneYamlDto), mai una
// chiave libera che il cliente possa inventare — vedi PolicyCliente.cs (Istruttoria.Abstractions).
internal sealed class ManopolaPolicyYamlDto
{
    public string? Nome { get; set; }
    public bool Obbligatoria { get; set; }
    public decimal? Default { get; set; }
    public decimal? IntervalloMin { get; set; }
    public decimal? IntervalloMax { get; set; }
    public string? Descrizione { get; set; }
}

internal sealed class AliasConcettoYamlDto
{
    public string? Documento { get; set; }
    public string? Campo { get; set; }
}

internal sealed class ConcettoCanonicoYamlDto
{
    public string? Id { get; set; }
    public string? Nome { get; set; }
    public List<AliasConcettoYamlDto>? Da { get; set; }
}

// istruttoria-libreria-prodotti-spec.md §3.2: cambia solo 'nome'/'icona' di un documento usato dal
// catalogo — mai 'riconoscimento' (fuori dalla grammatica dichiarata dalla spec).
internal sealed class SovrascriviYamlDto
{
    public string? Nome { get; set; }
    public string? Icona { get; set; }
}

// istruttoria-libreria-prodotti-spec.md §3.1/§3.2: una voce di documenti[] in una definizione prodotto —
// o un riferimento 'usa:' al catalogo (con 'solo_campi'/'campi_extra'/'sovrascrivi' opzionali), o un
// documento inline (id:+campi:, come lo schema originale). RisolutoreCatalogo (Istruttoria.Core) decide
// quale forma si applica, mai questo DTO — resta un semplice contenitore di tutte le chiavi possibili.
internal sealed class DocumentoRifYamlDto
{
    public string? Usa { get; set; }
    public List<string>? SoloCampi { get; set; }
    public List<CampoYamlDto>? CampiExtra { get; set; }
    public SovrascriviYamlDto? Sovrascrivi { get; set; }

    public string? Id { get; set; }
    public string? Nome { get; set; }
    public string? Icona { get; set; }
    public string? Famiglia { get; set; }
    public RiconoscimentoYamlDto? Riconoscimento { get; set; }
    public List<CampoYamlDto>? Campi { get; set; }
}

internal sealed class ChecklistYamlDto
{
    public List<string>? Comuni { get; set; }
    public Dictionary<string, List<string>>? PerVariante { get; set; }
}

internal sealed class RegolaDeduzioneYamlDto
{
    public string? SePresente { get; set; }
    public string? Allora { get; set; }
}

internal sealed class DeduzioneVarianteYamlDto
{
    public List<RegolaDeduzioneYamlDto>? Regole { get; set; }
    public string? Predefinita { get; set; }
}

internal sealed class ValidatoreYamlDto
{
    public string? Campo { get; set; }
    public string? Tipo { get; set; }
    public string? Gravita { get; set; }
}

internal sealed class ConfrontoYamlDto
{
    public string? Id { get; set; }
    public string? Nome { get; set; }
    public string? Tipo { get; set; }
    public string? Campo { get; set; }
    public double? TolleranzaRelativa { get; set; }
    public List<string>? Normalizza { get; set; }
    public string? Espressione { get; set; }
    public string? RichiediDocumento { get; set; }
    public string? Quando { get; set; }
    public string? Gravita { get; set; }
    public string? Spiegazione { get; set; }
    public string? Famiglia { get; set; }
    public Dictionary<string, bool>? ApplicaPerVariante { get; set; }
    public string? TolleranzaRelativaPolicy { get; set; }
    public string? Gruppo { get; set; }
}

internal sealed class AmlYamlDto
{
    public bool Attivo { get; set; }
    public string? CampoSoggetto { get; set; }
}

internal sealed class CalcoloYamlDto
{
    public string? Id { get; set; }
    public string? Nome { get; set; }
    public string? Motore { get; set; }
    public string? Riferimento { get; set; }
    public List<string>? Input { get; set; }
    public Dictionary<string, object>? Parametri { get; set; }
    // Punto Policy Cliente, Tappa B gruppo 1: chiave di
    // 'parametri' -> nome di una manopola di policy. Stesso idioma di ConfrontoYamlDto.TolleranzaRelativaPolicy,
    // a livello di singola chiave invece che di campo dedicato: 'parametri' resta un dizionario libero, quindi
    // qui la corrispondenza è chiave->manopola, non un secondo campo parallelo per ogni possibile parametro.
    public Dictionary<string, string>? ParametriPolicy { get; set; }
    public bool MostraPassaggi { get; set; }
    public string? Espressione { get; set; }
}

// D4: stessa forma di CalcoloYamlDto, senza
// 'input'/'mostra_passaggi'/'espressione' (un output non ha passaggi ispezionabili né un motore
// 'espressione' sensato — genera un documento, non un numero) e con 'campi' al posto di 'input': una
// mappa nome-logico -> identificatore, non una lista di nomi grezzi.
internal sealed class OutputYamlDto
{
    public string? Id { get; set; }
    public string? Nome { get; set; }
    public string? Motore { get; set; }
    public string? Riferimento { get; set; }
    public Dictionary<string, string>? Campi { get; set; }
    public Dictionary<string, object>? Parametri { get; set; }
}

internal sealed class FermataYamlDto
{
    public string? Id { get; set; }
    public string? Quando { get; set; }
    public string? Domanda { get; set; }
    public string? Dopo { get; set; }
}

internal sealed class PipelineNodoYamlDto
{
    public string? Id { get; set; }
    public string? Nome { get; set; }
    public string? Capacita { get; set; }
    public string? Nota { get; set; }
}

internal sealed class GiudiceYamlDto
{
    public string? Rubrica { get; set; }
    public bool Attivo { get; set; }
    /// <summary>D1.3. Assente dallo YAML → <c>null</c>, non un default silenzioso: <see cref="DefinizioneLoader"/> applica esplicitamente 'attenzione' come default, cosí resta visibile chi lo sta assumendo.</summary>
    public string? Gravita { get; set; }
}

internal sealed class StimaManualeYamlDto
{
    // Punto 1, passo B: nullable — esattamente uno fra
    // 'minuti_per_pratica' (letterale) e 'minuti_per_pratica_policy' (manopola) dev'essere dichiarato
    // (V44), mai un default C# silenzioso su un numero che il prodotto non conosce davvero (il tempo
    // medio a pratica lo dichiara chi lo conosce: il cliente, non noi).
    public int? MinutiPerPratica { get; set; }
    public string? MinutiPerPraticaPolicy { get; set; }
    public string? Fonte { get; set; }
}
