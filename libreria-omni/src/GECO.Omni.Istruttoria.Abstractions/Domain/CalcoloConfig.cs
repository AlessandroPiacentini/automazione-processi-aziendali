namespace GECO.Omni.Istruttoria;

/// <summary>
/// Un calcolo di dominio dichiarato nella definizione (spec §3.2/§3.5). L'engine (<c>CalcoloRunner</c>,
/// Istruttoria.Abstractions) risolve <see cref="Riferimento"/> a un <see cref="ICalcoloDominio"/>
/// quando <see cref="Motore"/> è <see cref="MotoreCalcoloValori.CSharp"/>, oppure valuta
/// <see cref="Espressione"/> con il <c>Valutatore</c> (Espressioni/) quando è
/// <see cref="MotoreCalcoloValori.Espressione"/> — mai entrambi valorizzati per lo stesso calcolo.
/// </summary>
public sealed record CalcoloConfig(
    string Id,
    string Nome,
    string Motore,
    string? Riferimento,
    IReadOnlyList<string> Input,
    IReadOnlyDictionary<string, object?> Parametri,
    bool MostraPassaggi,
    string? Espressione = null);

/// <summary>Vocabolario dei motori di calcolo ammessi. <see cref="Python"/> è fuori scope (spec §8): il runner deve lanciare <c>NotSupportedException</c> con messaggio esplicito, non un errore silenzioso.</summary>
public static class MotoreCalcoloValori
{
    /// <summary>Il calcolo è eseguito da un <see cref="ICalcoloDominio"/> risolto da <c>CalcoloConfig.Riferimento</c>.</summary>
    public const string CSharp = "csharp";
    /// <summary>Il calcolo è espresso nel linguaggio di espressioni (spec §3.6).</summary>
    public const string Espressione = "espressione";
    /// <summary>Fuori scope (spec §8): il runner deve lanciare <c>NotSupportedException</c> con messaggio esplicito.</summary>
    public const string Python = "python";

    /// <summary>
    /// L'insieme completo dei motori di calcolo ammessi (regola V30, Tappa 1.4
    /// `ORDINE-LAVORO-PRODOTTO-CQS.md`) — a differenza di ogni altra classe <c>*Valori</c> di questo
    /// progetto, prima di V30 non esisteva. <see cref="Python"/> vi appartiene: è un valore di
    /// vocabolario legittimo (rifiutato rumorosamente a runtime da <c>CalcoloRunner</c>, non un typo) —
    /// un valore FUORI da questo insieme (es. <c>"pyton"</c>) è quello che V30 deve intercettare al
    /// caricamento, prima che il calcolo giri.
    /// </summary>
    public static readonly IReadOnlySet<string> Tutti = new HashSet<string> { CSharp, Espressione, Python };
}
