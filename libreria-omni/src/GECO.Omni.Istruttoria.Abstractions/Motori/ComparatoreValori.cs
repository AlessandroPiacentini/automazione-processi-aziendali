using System.Globalization;

namespace GECO.Omni.Istruttoria;

/// <summary>
/// Un solo posto che decide se due valori grezzi (stringa, come estratti da un documento) rappresentano
/// lo stesso fatto — riusato da <see cref="ConfrontoEngine"/> (<c>confronti[]</c> di tipo uguaglianza)
/// e da <see cref="ConsolidamentoPratica.RilevaDisaccordi"/> (Punto 0 — la rete di sicurezza
/// sui campi multi-documento non coperti da un confronto dichiarato). Prima di questa classe erano due
/// implementazioni indipendenti: quella di <c>RilevaDisaccordi</c> confrontava le date come stringa
/// grezza — "2021-09-26" e "26/09/2021" (la stessa data, due formati) risultavano "in disaccordo" per
/// costruzione, rumore sistematico su ogni fascicolo. Stessa lezione dell'aritmetica finita nel giudice
///: se restano due nozioni di "uguale" divergono prima o
/// poi — un concetto, un posto solo (Punto 0, correzione 2026-08-31).
/// </summary>
public static class ComparatoreValori
{
    /// <summary>
    /// Formati data accettati in ordine di tentativo: ISO (quello che <c>ValoreDaStringa</c> normalizza
    /// per il tipo Data del Punto 1) e italiano (quello osservato dal vivo su
    /// <c>CertificatoStipendioQuotaCedibile.DataAssunzione</c> — la stessa data di <c>BustaPaga</c>, ma
    /// il documento la riporta in un formato diverso). Mai un tentativo parziale: <see cref="DateOnly.TryParseExact(string,string,IFormatProvider,DateTimeStyles,out DateOnly)"/>
    /// richiede l'intera stringa nel formato esatto.
    /// </summary>
    private static readonly string[] FormatiData = ["yyyy-MM-dd", "dd/MM/yyyy"];

    /// <summary>Prova a interpretare un valore come data di calendario in uno dei formati noti. <c>null</c> se non riesce in nessuno — mai una data inventata.</summary>
    public static DateOnly? ProvaAnalizzaData(string? valore)
    {
        if (string.IsNullOrWhiteSpace(valore))
            return null;

        foreach (var formato in FormatiData)
        {
            if (DateOnly.TryParseExact(valore, formato, CultureInfo.InvariantCulture, DateTimeStyles.None, out var data))
                return data;
        }
        return null;
    }

    /// <summary>
    /// Interpreta un importo scritto come testo da un estrattore (D10, osservato il 21 settembre 2026).
    /// I PDF italiani stampano gli importi come "17.485,00" e il modello li copia a volte così, a volte in
    /// forma canonica ("17485.00"), a volte con la sola virgola decimale ("17485,00") — nella stessa
    /// esecuzione due letture dello stesso documento possono scriverli in due modi. Prima di questa
    /// funzione <c>decimal.TryParse(NumberStyles.Number, InvariantCulture)</c> trattava la virgola come
    /// separatore delle migliaia: "17485,00" diventava 1.748.500 (una pratica pulita bloccata) e
    /// "17.485,00" non era interpretabile. Regole, tutte esatte — nessuna euristica sul contesto:
    /// <list type="bullet">
    /// <item>punto e virgola presenti: l'ultimo è il separatore decimale, l'altro raggruppa le migliaia
    /// (gruppi di tre cifre, il primo di 1-3 e non zero iniziale) — "17.485,00" e "17,485.00" valgono 17485;</item>
    /// <item>un solo tipo di separatore, più di una volta: sono migliaia ("1.234.567") o l'importo è invalido;</item>
    /// <item>un solo separatore, una volta: è il separatore decimale ("17485,00", "17485.00"), <b>salvo</b> il
    /// caso ambiguo — esattamente tre cifre dopo il separatore e 1-3 cifre non nulle prima ("1.748",
    /// "1,748"): potrebbe essere 1,748 o 1748 e non si sceglie, <c>null</c> — mai un importo inventato;</item>
    /// <item>simboli, spazi interni, separatore finale, raggruppamenti irregolari: <c>null</c>.</item>
    /// </list>
    /// <c>null</c> è l'esito "non interpretabile": chi lo riceve lo tratta come <c>Indeterminato</c>
    /// (un confronto "non valutabile", mai un numero al posto di un dato che non c'è).
    /// </summary>
    public static decimal? ProvaAnalizzaDecimale(string? valore)
    {
        var s = valore?.Trim();
        if (string.IsNullOrEmpty(s))
            return null;

        var negativo = s[0] == '-';
        if (s[0] is '+' or '-')
            s = s[1..];
        if (s.Length == 0 || s.Any(c => !char.IsAsciiDigit(c) && c != '.' && c != ','))
            return null;

        var ultimoPunto = s.LastIndexOf('.');
        var ultimaVirgola = s.LastIndexOf(',');
        string interi;
        string decimali = "";

        if (ultimoPunto >= 0 && ultimaVirgola >= 0)
        {
            var decimale = ultimoPunto > ultimaVirgola ? '.' : ',';
            var migliaia = decimale == '.' ? ',' : '.';
            var posizione = Math.Max(ultimoPunto, ultimaVirgola);
            interi = s[..posizione];
            decimali = s[(posizione + 1)..];
            if (decimali.Length == 0 || interi.Contains(decimale) || !RaggruppamentoValido(interi, migliaia))
                return null;
            interi = interi.Replace(migliaia.ToString(), "");
        }
        else if (ultimoPunto >= 0 || ultimaVirgola >= 0)
        {
            var separatore = ultimoPunto >= 0 ? '.' : ',';
            if (s.Count(c => c == separatore) > 1)
            {
                if (!RaggruppamentoValido(s, separatore))
                    return null;
                interi = s.Replace(separatore.ToString(), "");
            }
            else
            {
                var posizione = s.IndexOf(separatore);
                interi = s[..posizione];
                decimali = s[(posizione + 1)..];
                if (decimali.Length == 0 || (decimali.Length == 3 && interi.Length is >= 1 and <= 3 && interi != "0"))
                    return null;
            }
        }
        else
        {
            interi = s;
        }

        var testo = (interi.Length == 0 ? "0" : interi) + (decimali.Length > 0 ? "." + decimali : "");
        if (!decimal.TryParse(testo, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var importo))
            return null;
        return negativo ? -importo : importo;
    }

    /// <summary>Gruppi di tre cifre separati da <paramref name="separatore"/>: il primo di 1-3 cifre, senza zero iniziale.</summary>
    private static bool RaggruppamentoValido(string testo, char separatore)
    {
        var gruppi = testo.Split(separatore);
        if (gruppi.Length < 2 || gruppi[0].Length is < 1 or > 3 || gruppi[0][0] == '0')
            return false;
        return gruppi.Skip(1).All(g => g.Length == 3) && gruppi.All(g => g.All(char.IsAsciiDigit));
    }

    /// <summary>Normalizzazione dichiarata (maiuscolo/senza_spazi) di un valore testuale — stessa logica già in uso per i confronti di tipo uguaglianza.</summary>
    public static string Normalizza(string? valore, IReadOnlyList<string>? normalizza)
    {
        var s = valore ?? "";
        if (normalizza is null)
            return s;

        if (normalizza.Contains(NormalizzaValori.Maiuscolo))
            s = s.ToUpperInvariant();
        if (normalizza.Contains(NormalizzaValori.SenzaSpazi))
            s = s.Replace(" ", "");
        return s;
    }

    /// <summary>
    /// Decide se due valori grezzi rappresentano lo stesso fatto, secondo il tipo dichiarato nello
    /// schema per quel campo (<c>campi[].tipo</c>): <c>"date"</c> confronta per calendario (mai per
    /// stringa grezza — formati diversi della stessa data non sono un disaccordo), <c>"decimal"</c>/
    /// <c>"int"</c> confronta con una tolleranza assoluta (arrotondamento di rappresentazione, non di
    /// sostanza — default 0,01, la stessa già in uso per i confronti di tipo uguaglianza), altrimenti
    /// stringa con la normalizzazione dichiarata (<c>null</c> = nessuna, confronto esatto). Se il tipo è
    /// <c>"date"</c>/<c>"decimal"</c> ma uno dei due valori non è interpretabile come tale, ricade sul
    /// confronto testuale — mai un'eccezione, mai un match per costruzione.
    /// </summary>
    public static bool ValoriEquivalenti(string? a, string? b, string? tipoCampo, IReadOnlyList<string>? normalizza, decimal tolleranzaAssoluta = 0.01m)
    {
        if (tipoCampo == "date")
        {
            var dataA = ProvaAnalizzaData(a);
            var dataB = ProvaAnalizzaData(b);
            if (dataA is not null && dataB is not null)
                return dataA == dataB;
        }
        else if (tipoCampo is "decimal" or "int")
        {
            var decA = ProvaAnalizzaDecimale(a);
            var decB = ProvaAnalizzaDecimale(b);
            if (decA is not null && decB is not null)
                return Math.Abs(decA.Value - decB.Value) <= tolleranzaAssoluta;
        }

        return Normalizza(a, normalizza) == Normalizza(b, normalizza);
    }
}
