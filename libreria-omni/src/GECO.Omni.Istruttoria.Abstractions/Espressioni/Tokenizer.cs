using System.Text;

namespace GECO.Omni.Istruttoria;

/// <summary>Categoria lessicale di un <see cref="Token"/> del linguaggio di espressioni (spec §3.6).</summary>
public enum TipoToken
{
    /// <summary>Letterale decimale.</summary>
    Numero,
    /// <summary>Letterale stringa fra apici singoli.</summary>
    Stringa,
    /// <summary>Nome di campo, variabile di contesto o funzione.</summary>
    Identificatore,
    /// <summary>Operatore aritmetico, di confronto o logico.</summary>
    Operatore,
    /// <summary>Parentesi aperta <c>(</c>.</summary>
    ParentesiAperta,
    /// <summary>Parentesi chiusa <c>)</c>.</summary>
    ParentesiChiusa,
    /// <summary>Separatore <c>,</c> fra argomenti di funzione.</summary>
    Virgola,
}

/// <summary>Un token lessicale con la sua posizione (offset carattere) nell'espressione sorgente.</summary>
public sealed record Token(TipoToken Tipo, string Testo, int Posizione);

/// <summary>Un carattere non riconosciuto dalla grammatica del valutatore di espressioni (spec §3.6). Mai un'eccezione generica: sempre con posizione.</summary>
public sealed class ErroreLessicaleException(string messaggio, int posizione) : Exception(messaggio)
{
    /// <summary>L'offset carattere nell'espressione sorgente dove è stato trovato il problema.</summary>
    public int Posizione { get; } = posizione;
}

/// <summary>
/// Lexer del linguaggio di espressioni chiuso di spec §3.6: letterali (numeri decimali, stringhe fra
/// apici singoli), identificatori, operatori (<c>+ - * / % == != &lt; &lt;= &gt; &gt;= &amp;&amp; || !</c>),
/// parentesi, virgola (per gli argomenti di funzione). Nessuna valutazione qui — solo tokenizzazione,
/// condivisa fra <c>DefinizioneValidator</c> (regola V9, Fase 1) e il valutatore vero (Fase 2).
/// </summary>
public static class Tokenizer
{
    private static readonly string[] OperatoriDueCaratteri = ["==", "!=", "<=", ">=", "&&", "||"];
    private const string OperatoriUnCarattere = "+-*/%<>!";

    /// <summary>Tokenizza un'espressione, lanciando <see cref="ErroreLessicaleException"/> al primo carattere non riconosciuto o stringa non terminata.</summary>
    public static IReadOnlyList<Token> Tokenizza(string espressione)
    {
        var token = new List<Token>();
        var i = 0;
        while (i < espressione.Length)
        {
            var c = espressione[i];

            if (char.IsWhiteSpace(c)) { i++; continue; }

            switch (c)
            {
                case '(': token.Add(new Token(TipoToken.ParentesiAperta, "(", i)); i++; continue;
                case ')': token.Add(new Token(TipoToken.ParentesiChiusa, ")", i)); i++; continue;
                case ',': token.Add(new Token(TipoToken.Virgola, ",", i)); i++; continue;
            }

            if (c == '\'')
            {
                var inizio = i;
                i++;
                var sb = new StringBuilder();
                while (true)
                {
                    if (i >= espressione.Length)
                        throw new ErroreLessicaleException("Stringa non terminata: manca l'apice singolo di chiusura.", inizio);
                    if (espressione[i] == '\'')
                    {
                        if (i + 1 < espressione.Length && espressione[i + 1] == '\'')
                        {
                            sb.Append('\'');
                            i += 2;
                            continue;
                        }
                        i++;
                        break;
                    }
                    sb.Append(espressione[i]);
                    i++;
                }
                token.Add(new Token(TipoToken.Stringa, sb.ToString(), inizio));
                continue;
            }

            if (char.IsDigit(c))
            {
                var inizio = i;
                var puntoVisto = false;
                while (i < espressione.Length && (char.IsDigit(espressione[i]) || (espressione[i] == '.' && !puntoVisto)))
                {
                    if (espressione[i] == '.') puntoVisto = true;
                    i++;
                }
                token.Add(new Token(TipoToken.Numero, espressione[inizio..i], inizio));
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                var inizio = i;
                while (i < espressione.Length && (char.IsLetterOrDigit(espressione[i]) || espressione[i] == '_'))
                    i++;
                token.Add(new Token(TipoToken.Identificatore, espressione[inizio..i], inizio));
                continue;
            }

            if (i + 1 < espressione.Length && OperatoriDueCaratteri.Contains(espressione.Substring(i, 2)))
            {
                token.Add(new Token(TipoToken.Operatore, espressione.Substring(i, 2), i));
                i += 2;
                continue;
            }

            if (OperatoriUnCarattere.IndexOf(c) >= 0)
            {
                token.Add(new Token(TipoToken.Operatore, c.ToString(), i));
                i++;
                continue;
            }

            throw new ErroreLessicaleException($"Carattere non riconosciuto nell'espressione: '{c}'.", i);
        }

        return token;
    }
}
