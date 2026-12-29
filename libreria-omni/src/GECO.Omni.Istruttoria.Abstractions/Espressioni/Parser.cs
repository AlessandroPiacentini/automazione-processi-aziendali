namespace GECO.Omni.Istruttoria;

/// <summary>
/// Parser a precedenza per il linguaggio di espressioni (spec §3.6). Precedenza dalla più bassa alla
/// più alta: <c>||</c>, <c>&amp;&amp;</c>, uguaglianza (<c>== !=</c>), relazionale (<c>&lt; &lt;= &gt; &gt;=</c>),
/// additiva (<c>+ -</c>), moltiplicativa (<c>* / %</c>), unaria (<c>! -</c>), primaria (letterali,
/// identificatori, chiamate di funzione, parentesi).
/// </summary>
public static class Parser
{
    /// <summary>
    /// Analizza un'espressione in un albero sintattico. Una chiamata a un nome fuori dalla whitelist
    /// chiusa (spec §3.6) — l'unico modo in cui questo linguaggio potrebbe invocare codice arbitrario —
    /// è respinta qui, allo stesso titolo di un carattere non riconosciuto: <see cref="ErroreLessicaleException"/>,
    /// non un errore di validazione recuperabile. Ogni altro problema di grammatica (parentesi non
    /// bilanciate, token inatteso, espressione vuota) è <see cref="ErroreSintassiEspressioneException"/>.
    /// </summary>
    public static NodoEspressione Analizza(string espressione)
    {
        var token = Tokenizer.Tokenizza(espressione);
        if (token.Count == 0)
            throw new ErroreSintassiEspressioneException("L'espressione è vuota.", 0);

        var stato = new Stato(token, espressione.Length);
        var nodo = stato.AnalizzaOr();
        if (!stato.Fine)
            throw new ErroreSintassiEspressioneException($"Token inatteso: '{stato.Corrente.Testo}'.", stato.Corrente.Posizione);

        return nodo;
    }

    private sealed class Stato(IReadOnlyList<Token> token, int lunghezzaSorgente)
    {
        private int _indice;

        public bool Fine => _indice >= token.Count;

        public Token Corrente => Fine
            ? new Token(TipoToken.Operatore, string.Empty, lunghezzaSorgente)
            : token[_indice];

        private Token Avanza()
        {
            var t = Corrente;
            _indice++;
            return t;
        }

        private bool Prova(TipoToken tipo, string? testo = null)
        {
            if (Fine || Corrente.Tipo != tipo) return false;
            if (testo is not null && Corrente.Testo != testo) return false;
            return true;
        }

        private bool ProvaOperatore(params string[] operatori) =>
            !Fine && Corrente.Tipo == TipoToken.Operatore && operatori.Contains(Corrente.Testo);

        public NodoEspressione AnalizzaOr()
        {
            var sinistra = AnalizzaAnd();
            while (ProvaOperatore("||"))
            {
                var op = Avanza().Testo;
                sinistra = new NodoOperazioneBinaria(op, sinistra, AnalizzaAnd());
            }
            return sinistra;
        }

        private NodoEspressione AnalizzaAnd()
        {
            var sinistra = AnalizzaUguaglianza();
            while (ProvaOperatore("&&"))
            {
                var op = Avanza().Testo;
                sinistra = new NodoOperazioneBinaria(op, sinistra, AnalizzaUguaglianza());
            }
            return sinistra;
        }

        private NodoEspressione AnalizzaUguaglianza()
        {
            var sinistra = AnalizzaRelazionale();
            while (ProvaOperatore("==", "!="))
            {
                var op = Avanza().Testo;
                sinistra = new NodoOperazioneBinaria(op, sinistra, AnalizzaRelazionale());
            }
            return sinistra;
        }

        private NodoEspressione AnalizzaRelazionale()
        {
            var sinistra = AnalizzaAdditiva();
            while (ProvaOperatore("<", "<=", ">", ">="))
            {
                var op = Avanza().Testo;
                sinistra = new NodoOperazioneBinaria(op, sinistra, AnalizzaAdditiva());
            }
            return sinistra;
        }

        private NodoEspressione AnalizzaAdditiva()
        {
            var sinistra = AnalizzaMoltiplicativa();
            while (ProvaOperatore("+", "-"))
            {
                var op = Avanza().Testo;
                sinistra = new NodoOperazioneBinaria(op, sinistra, AnalizzaMoltiplicativa());
            }
            return sinistra;
        }

        private NodoEspressione AnalizzaMoltiplicativa()
        {
            var sinistra = AnalizzaUnaria();
            while (ProvaOperatore("*", "/", "%"))
            {
                var op = Avanza().Testo;
                sinistra = new NodoOperazioneBinaria(op, sinistra, AnalizzaUnaria());
            }
            return sinistra;
        }

        private NodoEspressione AnalizzaUnaria()
        {
            if (ProvaOperatore("!", "-"))
            {
                var op = Avanza().Testo;
                return new NodoOperazioneUnaria(op, AnalizzaUnaria());
            }
            return AnalizzaPrimaria();
        }

        private NodoEspressione AnalizzaPrimaria()
        {
            if (Fine)
                throw new ErroreSintassiEspressioneException("Fine inattesa dell'espressione.", lunghezzaSorgente);

            var t = Corrente;

            if (Prova(TipoToken.Numero))
            {
                Avanza();
                return new NodoLetteraleDecimale(decimal.Parse(t.Testo, System.Globalization.CultureInfo.InvariantCulture));
            }

            if (Prova(TipoToken.Stringa))
            {
                Avanza();
                return new NodoLetteraleStringa(t.Testo);
            }

            if (Prova(TipoToken.ParentesiAperta))
            {
                Avanza();
                var interno = AnalizzaOr();
                if (!Prova(TipoToken.ParentesiChiusa))
                    throw new ErroreSintassiEspressioneException("Parentesi non bilanciate: manca ')'.", Corrente.Posizione);
                Avanza();
                return interno;
            }

            if (Prova(TipoToken.Identificatore))
            {
                Avanza();
                switch (t.Testo)
                {
                    case "true": return new NodoLetteraleBooleano(true);
                    case "false": return new NodoLetteraleBooleano(false);
                    case "null": return new NodoLetteraleNullo();
                }

                if (Prova(TipoToken.ParentesiAperta))
                {
                    if (!VocabolarioEspressioni.FunzioniAmmesse.Contains(t.Testo))
                        throw new ErroreLessicaleException($"'{t.Testo}' non è una funzione ammessa.", t.Posizione);

                    Avanza();
                    var argomenti = new List<NodoEspressione>();
                    if (!Prova(TipoToken.ParentesiChiusa))
                    {
                        argomenti.Add(AnalizzaOr());
                        while (Prova(TipoToken.Virgola))
                        {
                            Avanza();
                            argomenti.Add(AnalizzaOr());
                        }
                    }
                    if (!Prova(TipoToken.ParentesiChiusa))
                        throw new ErroreSintassiEspressioneException($"Parentesi non bilanciate nella chiamata a '{t.Testo}': manca ')'.", Corrente.Posizione);
                    Avanza();
                    return new NodoChiamataFunzione(t.Testo, argomenti);
                }

                return new NodoIdentificatore(t.Testo);
            }

            throw new ErroreSintassiEspressioneException($"Token inatteso: '{t.Testo}'.", t.Posizione);
        }
    }
}
