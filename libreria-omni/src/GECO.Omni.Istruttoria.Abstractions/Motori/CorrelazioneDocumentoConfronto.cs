using System.Text.RegularExpressions;

namespace GECO.Omni.Istruttoria;

/// <summary>
/// Blocco 1b: a quale documento si
/// riferisce un <see cref="Confronto"/> di famiglia <see cref="FamigliaConfrontoValori.Scadenza"/> — per
/// popolare lo stato di ciascuna riga della checklist (presente/scaduto/in scadenza) senza duplicare la
/// logica di valutazione (<c>ConfrontoEngine</c> resta l'unica fonte di verità sull'esito). Puramente di
/// PRESENTAZIONE: non decide nulla, non tocca nessun esito — solo attribuisce, a fini di visualizzazione,
/// un confronto già valutato al documento che l'ha generato.
///
/// Nessun campo esplicito lega un <see cref="Confronto"/> a un documento (spec §3.2: un confronto di tipo
/// espressione dichiara solo la formula). La correlazione qui è per intersezione: gli identificatori
/// dell'espressione che NON sono variabili di contesto (<see cref="VocabolarioEspressioni.VariabiliContesto"/>)
/// appartengono al campo di un documento — se esattamente un documento della definizione dichiara uno di
/// quei nomi, è quello il documento correlato. Se zero o più di un documento corrispondono (espressione
/// ambigua o che non referenzia campi di documento), non c'è correlazione: nessuna riga viene marcata
/// scaduta/in scadenza per un'ipotesi non certa — un mancato riscontro resta "presente" senza dettaglio,
/// mai un dato inventato.
/// </summary>
public static class CorrelazioneDocumentoConfronto
{
    private static readonly Regex Identificatore = new(@"[A-Za-z_][A-Za-z0-9_]*", RegexOptions.Compiled);

    /// <summary>L'id del documento correlato a <paramref name="confronto"/>, o <c>null</c> se non determinabile con certezza.</summary>
    public static string? DocumentoCorrelato(Confronto confronto, DefinizioneFascicolo definizione)
    {
        if (string.IsNullOrWhiteSpace(confronto.Espressione))
            return null;

        var identificatori = Identificatore.Matches(confronto.Espressione)
            .Select(m => m.Value)
            .Where(tok => !VocabolarioEspressioni.VariabiliContesto.Contains(tok))
            .Distinct()
            .ToList();

        var documentiCorrispondenti = definizione.Documenti
            .Where(d => d.Campi.Any(c => identificatori.Contains(c.Nome)))
            .Select(d => d.Id)
            .Distinct()
            .ToList();

        return documentiCorrispondenti.Count == 1 ? documentiCorrispondenti[0] : null;
    }
}
