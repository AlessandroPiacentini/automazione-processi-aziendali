namespace GECO.Omni.Istruttoria;

/// <summary>F2.6 — vocabolario chiuso del metodo con cui un riquadro è stato trovato (o non trovato): serve alla misura (04-architettura-prodotto.md §5, colonna <c>metodo_localizzazione</c>).</summary>
public static class MetodoLocalizzazioneValori
{
    /// <summary><c>testoOriginale</c> trovato sulla <c>paginaSuggerita</c> — l'esito migliore, la sottostringa esatta letta dal modello è quella cercata, sulla pagina che il modello stesso ha dichiarato.</summary>
    public const string TestoOriginalePagina = "testo-originale-pagina";
    /// <summary><c>testoOriginale</c> non trovato (o assente/nessuna pagina suggerita): il valore normalizzato trovato sulla <c>paginaSuggerita</c>.</summary>
    public const string ValorePagina = "valore-pagina";
    /// <summary>Trovato solo cercando in tutto il documento (nessuna pagina suggerita, o non trovato sulla pagina suggerita).</summary>
    public const string ValoreDocumento = "valore-documento";
    /// <summary>Cercato (un testo era disponibile) ma non trovato in nessuna forma, in nessuna pagina.</summary>
    public const string NonTrovato = "non-trovato";

    /// <summary>Tutti i valori ammessi, nell'ordine di preferenza della ricerca.</summary>
    public static readonly IReadOnlyList<string> Tutti = [TestoOriginalePagina, ValorePagina, ValoreDocumento, NonTrovato];
}

/// <summary>Esito di una ricerca di riquadro: il riquadro (se trovato) e il metodo con cui è stato trovato (<see cref="MetodoLocalizzazioneValori"/>) — sempre valorizzato, anche quando <see cref="Riquadro"/> è <c>null</c> (<see cref="MetodoLocalizzazioneValori.NonTrovato"/>).</summary>
public sealed record EsitoLocalizzazione(RiquadroPagina? Riquadro, string Metodo)
{
    /// <summary>Nessun riquadro trovato — costante riusabile per non ripetere <c>new(null, MetodoLocalizzazioneValori.NonTrovato)</c> in ogni implementazione.</summary>
    public static readonly EsitoLocalizzazione NonTrovato = new(null, MetodoLocalizzazioneValori.NonTrovato);
}

/// <summary>
/// Localizza il riquadro (spec §4.3) di un testo estratto all'interno di un documento sorgente.
/// Tre livelli con fallback, mai un'eccezione: PDF con testo nativo (implementazione con PdfPig,
/// <c>Istruttoria.Core</c>) → box nello schema di risposta vision → <c>null</c> (D4: «posizione non
/// disponibile», mai un riquadro inventato).
///
/// <b>F2.6 — localizzazione ancorata</b>: quando il chiamante conosce <c>testoOriginale</c>
/// (la sottostringa esatta che il modello dichiara di aver letto, spec §5) e/o
/// <c>paginaSuggerita</c> (la pagina che il modello dichiara), la ricerca prova prima lì —
/// più precisa e più economica di scorrere l'intero documento. Ordine: (1) <c>testoOriginale</c>
/// su <c>paginaSuggerita</c>; (2) <c>valoreNormalizzato</c> su
/// <c>paginaSuggerita</c>; (3) <c>valoreNormalizzato</c> (o
/// <c>testoOriginale</c> se il primo è assente) in tutto il documento — lo stesso
/// comportamento di prima quando <c>paginaSuggerita</c> non è nota.
/// </summary>
public interface IRiquadroLocator
{
    /// <summary>Cerca il testo nel documento secondo l'ordine di priorità sopra.</summary>
    /// <param name="contenutoDocumento">Il documento, come bytes.</param>
    /// <param name="testoOriginale">La sottostringa esatta dichiarata dall'estrattore, o direttamente il valore normalizzato per l'uso a un solo livello (nessuna pagina/valore noti) — l'unico parametro obbligatorio.</param>
    /// <param name="paginaSuggerita">La pagina dichiarata dall'estrattore per <paramref name="testoOriginale"/>, se nota.</param>
    /// <param name="valoreNormalizzato">Il valore normalizzato del campo (fallback quando <paramref name="testoOriginale"/> non è la stessa cosa, es. un importo riformattato).</param>
    EsitoLocalizzazione Localizza(byte[] contenutoDocumento, string? testoOriginale, int? paginaSuggerita = null, string? valoreNormalizzato = null);
}
