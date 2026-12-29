namespace GECO.Omni.Istruttoria;

/// <summary>L'esito a tre stati di una condizione (spec §3.6) — mai solo vero/falso.</summary>
public enum EsitoCondizione
{
    /// <summary>La condizione è risultata vera.</summary>
    Vero,
    /// <summary>La condizione è risultata falsa.</summary>
    Falso,
    /// <summary>Un campo mancante o un'operazione non valida hanno impedito di decidere — mostrato come tale in UI, non blocca, ma compare nell'audit.</summary>
    Indeterminato,
}

/// <summary>
/// Valuta un albero sintattico (spec §3.6). Aritmetica sempre in <c>decimal</c>, cultura invariante.
/// Nessuna eccezione per dati di dominio scorretti (campo assente, divisione per zero, tipo
/// incompatibile): tutto propaga <see cref="Valore.Indeterminato"/>. Le uniche eccezioni sono di
/// grammatica (<see cref="ErroreLessicaleException"/>/<see cref="ErroreSintassiEspressioneException"/>),
/// sollevate da <see cref="Parser"/>/<see cref="Tokenizer"/> prima ancora di valutare.
/// </summary>
public static class Valutatore
{
    /// <summary>
    /// Analizza e valuta un'espressione come condizione booleana. Un'espressione sintatticamente non
    /// valida degrada a <see cref="EsitoCondizione.Indeterminato"/> invece di propagare l'eccezione —
    /// la validazione della definizione (V9) dovrebbe già averla scartata prima che arrivi qui, ma un
    /// motore non deve mai far cadere una run per un'espressione imprevista.
    /// </summary>
    public static EsitoCondizione ValutaCondizione(string espressione, IReadOnlyDictionary<string, Valore> identificatori)
    {
        NodoEspressione nodo;
        try
        {
            nodo = Parser.Analizza(espressione);
        }
        catch (Exception ex) when (ex is ErroreLessicaleException or ErroreSintassiEspressioneException)
        {
            return EsitoCondizione.Indeterminato;
        }

        return ATriStato(Valuta(nodo, identificatori));
    }

    /// <summary>Interno, non <c>private</c>: riusato da <see cref="ValutatoreConPassaggi"/> (D1.3, ORDINE-LAVORO-PRODOTTO-CQS.md) per i confronti espressione che vogliono anche i passaggi numerici.</summary>
    internal static EsitoCondizione ATriStato(Valore valore) => valore.Tipo switch
    {
        TipoValore.Booleano => valore.Booleano!.Value ? EsitoCondizione.Vero : EsitoCondizione.Falso,
        _ => EsitoCondizione.Indeterminato,
    };

    /// <summary>Valuta un nodo già analizzato. Esposto per chi vuole riusare lo stesso albero su più contesti senza ri-analizzarlo.</summary>
    public static Valore Valuta(NodoEspressione nodo, IReadOnlyDictionary<string, Valore> identificatori) => nodo switch
    {
        NodoLetteraleDecimale d => Valore.DiDecimale(d.Valore),
        NodoLetteraleStringa s => Valore.DiStringa(s.Valore),
        NodoLetteraleBooleano b => Valore.DiBooleano(b.Valore),
        NodoLetteraleNullo => Valore.Nullo,
        NodoIdentificatore id => identificatori.GetValueOrDefault(id.Nome, Valore.Indeterminato),
        NodoChiamataFunzione f => ValutaFunzione(f, identificatori),
        NodoOperazioneUnaria u => ValutaUnaria(u, identificatori),
        NodoOperazioneBinaria b => ValutaBinaria(b, identificatori),
        _ => Valore.Indeterminato,
    };

    private static Valore ValutaUnaria(NodoOperazioneUnaria nodo, IReadOnlyDictionary<string, Valore> ctx)
    {
        var operando = Valuta(nodo.Operando, ctx);
        return nodo.Operatore switch
        {
            "!" => operando.Tipo == TipoValore.Booleano ? Valore.DiBooleano(!operando.Booleano!.Value) : Valore.Indeterminato,
            "-" => operando.Tipo == TipoValore.Decimale ? Valore.DiDecimale(-operando.Decimale!.Value) : Valore.Indeterminato,
            _ => Valore.Indeterminato,
        };
    }

    private static Valore ValutaBinaria(NodoOperazioneBinaria nodo, IReadOnlyDictionary<string, Valore> ctx)
    {
        if (nodo.Operatore is "&&" or "||")
            return ValutaLogica(nodo, ctx);

        var sinistra = Valuta(nodo.Sinistra, ctx);
        var destra = Valuta(nodo.Destra, ctx);

        return nodo.Operatore switch
        {
            "+" or "-" or "*" or "/" or "%" => ValutaAritmetica(nodo.Operatore, sinistra, destra),
            "==" or "!=" => ValutaUguaglianza(nodo.Operatore, sinistra, destra),
            "<" or "<=" or ">" or ">=" => ValutaRelazionale(nodo.Operatore, sinistra, destra),
            _ => Valore.Indeterminato,
        };
    }

    // Corto circuito a tre stati: 'falso && x' è falso e 'vero || x' è vero anche se x è indeterminato
    // (lo stesso principio degli operatori logici a tre valori di SQL/Kleene).
    private static Valore ValutaLogica(NodoOperazioneBinaria nodo, IReadOnlyDictionary<string, Valore> ctx)
    {
        var sinistra = Valuta(nodo.Sinistra, ctx);
        if (nodo.Operatore == "&&" && sinistra is { Tipo: TipoValore.Booleano, Booleano: false })
            return Valore.DiBooleano(false);
        if (nodo.Operatore == "||" && sinistra is { Tipo: TipoValore.Booleano, Booleano: true })
            return Valore.DiBooleano(true);

        var destra = Valuta(nodo.Destra, ctx);
        if (sinistra.Tipo != TipoValore.Booleano || destra.Tipo != TipoValore.Booleano)
            return Valore.Indeterminato;

        return Valore.DiBooleano(nodo.Operatore == "&&"
            ? sinistra.Booleano!.Value && destra.Booleano!.Value
            : sinistra.Booleano!.Value || destra.Booleano!.Value);
    }

    private static Valore ValutaAritmetica(string operatore, Valore a, Valore b)
    {
        // Punto 1: aritmetica di date nativa — una data
        // meno una data è un numero di giorni, una data più/meno un numero di giorni è ancora una data.
        // Mai mescolata con l'aritmetica decimale sotto: un tipo incompatibile resta Indeterminato.
        if (a.Tipo == TipoValore.Data || b.Tipo == TipoValore.Data)
            return ValutaAritmeticaData(operatore, a, b);

        if (a.Tipo != TipoValore.Decimale || b.Tipo != TipoValore.Decimale)
            return Valore.Indeterminato;

        var x = a.Decimale!.Value;
        var y = b.Decimale!.Value;
        try
        {
            return operatore switch
            {
                "+" => Valore.DiDecimale(x + y),
                "-" => Valore.DiDecimale(x - y),
                "*" => Valore.DiDecimale(x * y),
                "/" => y == 0m ? Valore.Indeterminato : Valore.DiDecimale(x / y),
                "%" => y == 0m ? Valore.Indeterminato : Valore.DiDecimale(x % y),
                _ => Valore.Indeterminato,
            };
        }
        catch (OverflowException)
        {
            return Valore.Indeterminato;
        }
    }

    private static Valore ValutaAritmeticaData(string operatore, Valore a, Valore b)
    {
        try
        {
            if (a.Tipo == TipoValore.Data && b.Tipo == TipoValore.Data)
                return operatore == "-" ? Valore.DiDecimale(a.Data!.Value.DayNumber - b.Data!.Value.DayNumber) : Valore.Indeterminato;

            if (a.Tipo == TipoValore.Data && b.Tipo == TipoValore.Decimale && operatore is "+" or "-")
                return Valore.DiData(a.Data!.Value.AddDays(operatore == "+" ? (int)b.Decimale!.Value : -(int)b.Decimale!.Value));

            if (a.Tipo == TipoValore.Decimale && b.Tipo == TipoValore.Data && operatore == "+")
                return Valore.DiData(b.Data!.Value.AddDays((int)a.Decimale!.Value));

            return Valore.Indeterminato;
        }
        catch (Exception ex) when (ex is OverflowException or ArgumentOutOfRangeException)
        {
            return Valore.Indeterminato;
        }
    }

    private static Valore ValutaUguaglianza(string operatore, Valore a, Valore b)
    {
        if (a.Tipo == TipoValore.Indeterminato || b.Tipo == TipoValore.Indeterminato)
            return Valore.Indeterminato;

        var uguale = (a.Tipo, b.Tipo) switch
        {
            (TipoValore.Decimale, TipoValore.Decimale) => a.Decimale == b.Decimale,
            (TipoValore.Stringa, TipoValore.Stringa) => string.Equals(a.Stringa, b.Stringa, StringComparison.Ordinal),
            (TipoValore.Booleano, TipoValore.Booleano) => a.Booleano == b.Booleano,
            (TipoValore.Nullo, TipoValore.Nullo) => true,
            (TipoValore.Data, TipoValore.Data) => a.Data == b.Data,
            _ => false,
        };
        return Valore.DiBooleano(operatore == "==" ? uguale : !uguale);
    }

    private static Valore ValutaRelazionale(string operatore, Valore a, Valore b)
    {
        // Punto 1: due date si ordinano come due date —
        // prima di questo caso erano Stringa, confrontabili solo carattere per carattere (mai "prima/dopo").
        if (a.Tipo == TipoValore.Data && b.Tipo == TipoValore.Data)
            return Valore.DiBooleano(Confronta(operatore, a.Data!.Value.DayNumber, b.Data!.Value.DayNumber));

        if (a.Tipo != TipoValore.Decimale || b.Tipo != TipoValore.Decimale)
            return Valore.Indeterminato;

        return Valore.DiBooleano(Confronta(operatore, a.Decimale!.Value, b.Decimale!.Value));
    }

    private static bool Confronta<T>(string operatore, T x, T y) where T : IComparable<T> => operatore switch
    {
        "<" => x.CompareTo(y) < 0,
        "<=" => x.CompareTo(y) <= 0,
        ">" => x.CompareTo(y) > 0,
        ">=" => x.CompareTo(y) >= 0,
        _ => false,
    };

    private static Valore ValutaFunzione(NodoChiamataFunzione nodo, IReadOnlyDictionary<string, Valore> ctx)
    {
        var argomenti = nodo.Argomenti.Select(a => Valuta(a, ctx)).ToList();
        return nodo.Nome switch
        {
            "min" => Aggrega(argomenti, Math.Min),
            "max" => Aggrega(argomenti, Math.Max),
            "abs" => argomenti is [{ Tipo: TipoValore.Decimale } v] ? Valore.DiDecimale(Math.Abs(v.Decimale!.Value)) : Valore.Indeterminato,
            "round" => ValutaRound(argomenti),
            "presente" => argomenti.Count == 1 ? Valore.DiBooleano(EPresente(argomenti[0])) : Valore.Indeterminato,
            "assente" => argomenti.Count == 1 ? Valore.DiBooleano(!EPresente(argomenti[0])) : Valore.Indeterminato,
            "conta" => Valore.DiDecimale(argomenti.Count(EPresente)),
            "scostamento" => ValutaScostamento(argomenti),
            _ => Valore.Indeterminato,
        };
    }

    /// <summary>Un valore è "presente" quando non è mancante (<see cref="TipoValore.Indeterminato"/>) né esplicitamente <c>null</c>. A differenza di ogni altro operatore, <c>presente</c>/<c>assente</c> non propagano l'indeterminazione: sono il modo per decidere comunque.</summary>
    private static bool EPresente(Valore v) => v.Tipo is not (TipoValore.Indeterminato or TipoValore.Nullo);

    private static Valore Aggrega(IReadOnlyList<Valore> argomenti, Func<decimal, decimal, decimal> combina)
    {
        if (argomenti.Count == 0 || argomenti.Any(a => a.Tipo != TipoValore.Decimale))
            return Valore.Indeterminato;
        return Valore.DiDecimale(argomenti.Select(a => a.Decimale!.Value).Aggregate(combina));
    }

    private static Valore ValutaRound(IReadOnlyList<Valore> argomenti)
    {
        if (argomenti.Count is < 1 or > 2 || argomenti[0].Tipo != TipoValore.Decimale)
            return Valore.Indeterminato;

        var cifre = 0;
        if (argomenti.Count == 2)
        {
            if (argomenti[1].Tipo != TipoValore.Decimale)
                return Valore.Indeterminato;
            cifre = (int)argomenti[1].Decimale!.Value;
        }

        try
        {
            return Valore.DiDecimale(Math.Round(argomenti[0].Decimale!.Value, cifre, MidpointRounding.AwayFromZero));
        }
        catch (ArgumentOutOfRangeException)
        {
            return Valore.Indeterminato;
        }
    }

    /// <summary>Scostamento relativo fra due importi: <c>|a - b| / |b|</c>. Stessa nozione di "tolleranza relativa" di <c>Confronto.TolleranzaRelativa</c> (spec §3.2). <c>b == 0</c> è una divisione per zero come ogni altra: Indeterminato, salvo il caso banale <c>a == b == 0</c> (nessuno scostamento).</summary>
    private static Valore ValutaScostamento(IReadOnlyList<Valore> argomenti)
    {
        if (argomenti is not [{ Tipo: TipoValore.Decimale } a, { Tipo: TipoValore.Decimale } b])
            return Valore.Indeterminato;

        var riferimento = Math.Abs(b.Decimale!.Value);
        if (riferimento == 0m)
            return a.Decimale!.Value == 0m ? Valore.DiDecimale(0m) : Valore.Indeterminato;

        return Valore.DiDecimale(Math.Abs(a.Decimale!.Value - b.Decimale!.Value) / riferimento);
    }
}
