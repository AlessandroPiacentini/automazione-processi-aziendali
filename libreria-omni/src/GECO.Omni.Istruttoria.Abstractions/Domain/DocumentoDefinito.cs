namespace GECO.Omni.Istruttoria;

/// <summary>Come riconoscere un documento: alias del nome file (costo zero) + indizi di contenuto per il fallback AI. Spec §3.2.</summary>
public sealed record Riconoscimento(IReadOnlyList<string> AliasNomeFile, string? IndiziContenuto);

/// <summary>
/// Un campo estraibile da un documento. Equivalente generico di <c>CampoSchema</c> (Cqs.Core), con
/// l'aggiunta di <see cref="Critico"/> (fermata "fonte unica") e <see cref="Periodo"/> — il campo che
/// evita il falso positivo mensile/annuo di §3.3.
///
/// <para>
/// <see cref="Gravita"/> (Punto 1, passo B, `ORDINE-LAVORO-PRODOTTO-CQS.md`, 31 agosto 2026) — canale
/// (via <see cref="InstradamentoEsito"/>) quando <see cref="Obbligatorio"/> è vero e il campo non arriva
/// mai popolato in nessun documento della pratica che lo dichiara. Uno dei tre valori di
/// <see cref="GravitaValori.Tutte"/>, mai <c>null</c> a questo livello — il default esplicito
/// (<c>attenzione</c>, mai un default silenzioso nel DTO YAML) è deciso da <c>DefinizioneLoader</c>,
/// stesso principio di <c>GiudiceConfig.Gravita</c>.
/// </para>
/// </summary>
public sealed record CampoDefinito(
    string Id,
    string Nome,
    string Tipo,
    bool Obbligatorio,
    bool Critico,
    string? Descrizione,
    string? Periodo,
    string Gravita = GravitaValori.Attenzione);

/// <summary>Vocabolario chiuso dei tipi di campo ammessi (spec §3.2). Regola V14.</summary>
public static class TipoCampoValori
{
    /// <summary>Testo libero.</summary>
    public const string Stringa = "string";
    /// <summary>Importo in valuta, aritmetica <c>decimal</c>.</summary>
    public const string Decimale = "decimal";
    /// <summary>Data di calendario.</summary>
    public const string Data = "date";
    /// <summary>Numero intero.</summary>
    public const string Intero = "int";
    /// <summary>Vero/falso.</summary>
    public const string Booleano = "bool";

    /// <summary>L'insieme completo dei tipi di campo ammessi (regola V14).</summary>
    public static readonly IReadOnlySet<string> Tutti = new HashSet<string>
    {
        Stringa, Decimale, Data, Intero, Booleano,
    };
}

/// <summary>Vocabolario chiuso dei periodi ammessi (spec §3.3). Regola V14.</summary>
public static class PeriodoValori
{
    /// <summary>Il valore si riferisce a un singolo mese.</summary>
    public const string Mensile = "mensile";
    /// <summary>Il valore si riferisce all'intero anno.</summary>
    public const string Annuo = "annuo";
    /// <summary>Il valore è un dato puntuale, non periodico.</summary>
    public const string Puntuale = "puntuale";

    /// <summary>L'insieme completo dei periodi ammessi (regola V14).</summary>
    public static readonly IReadOnlySet<string> Tutti = new HashSet<string> { Mensile, Annuo, Puntuale };
}

/// <summary>
/// Vocabolario delle famiglie di documenti (`istruttoria-libreria-prodotti-spec.md` §5.2) — solo
/// raggruppamento per il compositore guidato (Fase E), mai validato: un documento senza famiglia o con
/// una famiglia non in questo elenco resta comunque utilizzabile, cade semplicemente in un gruppo
/// "altro" lato UI.
/// </summary>
public static class FamigliaValori
{
    /// <summary>Documenti che identificano la persona (carta d'identità, tessera sanitaria...).</summary>
    public const string Identita = "identita";
    /// <summary>Documenti che provano il reddito (busta paga, cedolino pensione, CU...).</summary>
    public const string Reddito = "reddito";
    /// <summary>Documenti bancari (estratto conto...).</summary>
    public const string Bancari = "bancari";
    /// <summary>Garanzie/polizze a supporto della pratica.</summary>
    public const string Garanzie = "garanzie";
    /// <summary>Contratti e moduli specifici del prodotto (SECCI, piano di ammortamento...).</summary>
    public const string Contrattuali = "contrattuali";
    /// <summary>Documenti specifici di un solo prodotto, senza una famiglia più generale.</summary>
    public const string Specifici = "specifici";

    /// <summary>L'insieme delle famiglie note, solo per il raggruppamento del compositore guidato — mai validato.</summary>
    public static readonly IReadOnlySet<string> Tutte = new HashSet<string>
    {
        Identita, Reddito, Bancari, Garanzie, Contrattuali, Specifici,
    };
}

/// <summary>
/// Un tipo di documento definito (sostituisce l'enum <c>TipoDocumento</c> cablato di CQS). Spec §3.2.
/// <see cref="Famiglia"/> (`istruttoria-libreria-prodotti-spec.md` §2.1/§5.2) è opzionale e solo
/// informativo — raggruppa i documenti nel selettore del compositore guidato, non partecipa a nessuna
/// regola di validazione.
/// </summary>
public sealed record DocumentoDefinito(
    string Id,
    string Nome,
    string Icona,
    Riconoscimento Riconoscimento,
    IReadOnlyList<CampoDefinito> Campi,
    string? Famiglia = null);
