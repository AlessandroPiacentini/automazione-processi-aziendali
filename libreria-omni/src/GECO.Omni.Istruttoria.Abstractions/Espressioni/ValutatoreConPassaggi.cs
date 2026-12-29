using System.Globalization;

namespace GECO.Omni.Istruttoria;

/// <summary>
/// Valuta un'espressione registrando ogni passaggio intermedio ispezionabile (spec §3.5: "la macchina
/// calcola e motiva") — estratto da <c>CalcoloRunner</c> (D1.3, ORDINE-LAVORO-PRODOTTO-CQS.md,
/// 2026-08-30) perché <c>ConfrontoEngine</c> ne aveva bisogno quanto <c>CalcoloRunner</c>: prima di
/// questa estrazione, un confronto <c>espressione</c> violato motivava solo con la <c>spiegazione</c>
/// statica dello YAML, mai coi numeri reali che avevano fatto fallire la condizione — la differenza fra
/// "non torna" e "non torna, ed ecco perché".
/// </summary>
public static class ValutatoreConPassaggi
{
    /// <summary>Analizza e valuta <paramref name="espressione"/>, registrando un <see cref="PassaggioCalcolo"/> per ogni operazione/chiamata di funzione il cui risultato è determinato. Un'espressione non analizzabile restituisce <see cref="Valore.Indeterminato"/> e nessun passaggio.</summary>
    public static (Valore Risultato, IReadOnlyList<PassaggioCalcolo> Passaggi) Valuta(string espressione, IReadOnlyDictionary<string, Valore> contesto)
    {
        NodoEspressione nodo;
        try
        {
            nodo = Parser.Analizza(espressione);
        }
        catch (Exception ex) when (ex is ErroreLessicaleException or ErroreSintassiEspressioneException)
        {
            return (Valore.Indeterminato, []);
        }

        var passaggi = new List<PassaggioCalcolo>();
        var risultato = ValutaConPassaggi(nodo, contesto, passaggi);
        return (risultato, passaggi);
    }

    /// <summary>Come <see cref="Valuta"/>, ma converte il risultato a tre stati (spec §3.6) — per i confronti <c>espressione</c>/le guardie <c>quando</c>.</summary>
    public static (EsitoCondizione Esito, IReadOnlyList<PassaggioCalcolo> Passaggi) ValutaCondizione(string espressione, IReadOnlyDictionary<string, Valore> contesto)
    {
        var (risultato, passaggi) = Valuta(espressione, contesto);
        return (Valutatore.ATriStato(risultato), passaggi);
    }

    /// <summary>
    /// Rivaluta l'albero un sotto-nodo alla volta (rivalutare ogni sottoalbero da capo è ridondante ma
    /// le espressioni di dominio sono piccole — non serve prestazioni particolari, serve ispezionabilità),
    /// registrando un passaggio per ogni operazione/chiamata di funzione il cui risultato è determinato.
    /// Un letterale o un identificatore da solo non è un "passaggio" di calcolo (è un input, non
    /// un'operazione) — non genera una riga. Se un sotto-risultato è indeterminato, la propagazione del
    /// <c>Valutatore</c> lo porta naturalmente fino alla radice: non serve fermare la visita qui, il
    /// chiamante scarta comunque i passaggi quando il risultato finale non serve.
    /// </summary>
    private static Valore ValutaConPassaggi(NodoEspressione nodo, IReadOnlyDictionary<string, Valore> contesto, List<PassaggioCalcolo> passaggi)
    {
        switch (nodo)
        {
            case NodoLetteraleDecimale or NodoLetteraleStringa or NodoLetteraleBooleano or NodoLetteraleNullo or NodoIdentificatore:
                return Valutatore.Valuta(nodo, contesto);

            case NodoOperazioneUnaria u:
                ValutaConPassaggi(u.Operando, contesto, passaggi);
                return RegistraSeDecimale(nodo, contesto, passaggi, Testo(nodo), $"Operazione unaria '{u.Operatore}'.");

            case NodoOperazioneBinaria b:
                ValutaConPassaggi(b.Sinistra, contesto, passaggi);
                ValutaConPassaggi(b.Destra, contesto, passaggi);
                return RegistraSeDecimale(nodo, contesto, passaggi, Testo(nodo), DescrizioneBinaria(b.Operatore));

            case NodoChiamataFunzione f:
                foreach (var arg in f.Argomenti)
                    ValutaConPassaggi(arg, contesto, passaggi);
                return RegistraSeDecimale(nodo, contesto, passaggi, Testo(nodo), $"Chiamata alla funzione '{f.Nome}'.");

            default:
                return Valutatore.Valuta(nodo, contesto);
        }
    }

    private static Valore RegistraSeDecimale(NodoEspressione nodo, IReadOnlyDictionary<string, Valore> contesto, List<PassaggioCalcolo> passaggi, string testo, string descrizione)
    {
        var risultato = Valutatore.Valuta(nodo, contesto);
        if (risultato.Tipo == TipoValore.Decimale)
            passaggi.Add(new PassaggioCalcolo(testo, descrizione, risultato.Decimale!.Value));
        return risultato;
    }

    private static string DescrizioneBinaria(string operatore) => operatore switch
    {
        "+" => "Somma.",
        "-" => "Sottrazione.",
        "*" => "Prodotto.",
        "/" => "Divisione.",
        "%" => "Resto della divisione.",
        "&&" or "||" => "Combinazione logica.",
        "==" or "!=" or "<" or "<=" or ">" or ">=" => "Confronto.",
        _ => "Operazione binaria.",
    };

    /// <summary>Ricostruisce la forma testuale leggibile di un sotto-albero, per <see cref="PassaggioCalcolo.Nome"/>.</summary>
    private static string Testo(NodoEspressione nodo) => nodo switch
    {
        NodoLetteraleDecimale d => d.Valore.ToString(CultureInfo.InvariantCulture),
        NodoLetteraleStringa s => $"'{s.Valore}'",
        NodoLetteraleBooleano b => b.Valore ? "true" : "false",
        NodoLetteraleNullo => "null",
        NodoIdentificatore id => id.Nome,
        NodoChiamataFunzione f => $"{f.Nome}({string.Join(", ", f.Argomenti.Select(Testo))})",
        NodoOperazioneUnaria u => $"{u.Operatore}{Testo(u.Operando)}",
        // Sempre fra parentesi, anche a costo di qualche parentesi ridondante al livello radice: una
        // resa senza parentesi che rispecchi silenziosamente la precedenza reale sarebbe ambigua da
        // leggere in un pannello.
        NodoOperazioneBinaria b => $"({Testo(b.Sinistra)} {b.Operatore} {Testo(b.Destra)})",
        _ => "?",
    };
}
