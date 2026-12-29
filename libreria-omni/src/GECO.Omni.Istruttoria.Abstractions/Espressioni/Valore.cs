namespace GECO.Omni.Istruttoria;

/// <summary>La forma di un <see cref="Valore"/>.</summary>
public enum TipoValore
{
    /// <summary>Aritmetica <c>decimal</c>, mai <c>double</c> (spec §3.6).</summary>
    Decimale,
    /// <summary>Testo.</summary>
    Stringa,
    /// <summary>Vero/falso.</summary>
    Booleano,
    /// <summary>Il letterale <c>null</c> — un valore assente per costruzione, non per mancanza di dati.</summary>
    Nullo,
    /// <summary>Un campo mancante, una divisione per zero, un'operazione su tipi incompatibili — mai un errore, sempre propagato.</summary>
    Indeterminato,
    /// <summary>
    /// Una data di calendario (<see cref="System.DateOnly"/>), mai una stringa (Punto 1,
    /// `ORDINE-LAVORO-PRODOTTO-CQS.md`, 2026-08-31) — prima di questo caso, un campo <c>tipo: date</c>
    /// diventava <see cref="Stringa"/> come ogni altro testo libero: confrontabile solo carattere per
    /// carattere, mai sottraibile/ordinabile. Ogni consumatore di uno di questi campi (Punto 0,
    /// `AnniServizio`, e le future regole di Strato 2 che toccano scadenze/età/anzianità) normalizza
    /// una volta sola in <c>ConsolidamentoPratica.ValoreDaStringa</c>, non con un parser ad-hoc per
    /// funzionalità.
    /// </summary>
    Data,
}

/// <summary>
/// Il valore prodotto dalla valutazione di un nodo (spec §3.6). Un'unione discriminata leggera: solo
/// il campo corrispondente a <see cref="Tipo"/> è significativo.
/// </summary>
public readonly struct Valore : IEquatable<Valore>
{
    private Valore(TipoValore tipo, decimal? decimale, string? stringa, bool? booleano, DateOnly? data)
    {
        Tipo = tipo;
        Decimale = decimale;
        Stringa = stringa;
        Booleano = booleano;
        Data = data;
    }

    /// <summary>La forma di questo valore.</summary>
    public TipoValore Tipo { get; }

    /// <summary>Valorizzato solo se <see cref="Tipo"/> è <see cref="TipoValore.Decimale"/>.</summary>
    public decimal? Decimale { get; }

    /// <summary>Valorizzato solo se <see cref="Tipo"/> è <see cref="TipoValore.Stringa"/>.</summary>
    public string? Stringa { get; }

    /// <summary>Valorizzato solo se <see cref="Tipo"/> è <see cref="TipoValore.Booleano"/>.</summary>
    public bool? Booleano { get; }

    /// <summary>Valorizzato solo se <see cref="Tipo"/> è <see cref="TipoValore.Data"/>.</summary>
    public DateOnly? Data { get; }

    /// <summary>Il valore che si propaga attraverso ogni operazione: un campo mancante, una divisione per zero, un tipo incompatibile.</summary>
    public static readonly Valore Indeterminato = new(TipoValore.Indeterminato, null, null, null, null);

    /// <summary>Il letterale <c>null</c>.</summary>
    public static readonly Valore Nullo = new(TipoValore.Nullo, null, null, null, null);

    /// <summary>Costruisce un valore decimale.</summary>
    public static Valore DiDecimale(decimal valore) => new(TipoValore.Decimale, valore, null, null, null);

    /// <summary>Costruisce un valore stringa.</summary>
    public static Valore DiStringa(string valore) => new(TipoValore.Stringa, null, valore, null, null);

    /// <summary>Costruisce un valore booleano.</summary>
    public static Valore DiBooleano(bool valore) => new(TipoValore.Booleano, null, null, valore, null);

    /// <summary>Costruisce un valore data.</summary>
    public static Valore DiData(DateOnly valore) => new(TipoValore.Data, null, null, null, valore);

    /// <inheritdoc />
    public bool Equals(Valore altro) => Tipo == altro.Tipo && Decimale == altro.Decimale
        && Stringa == altro.Stringa && Booleano == altro.Booleano && Data == altro.Data;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Valore v && Equals(v);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Tipo, Decimale, Stringa, Booleano, Data);
}
