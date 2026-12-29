using System.Globalization;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace GECO.Omni.Istruttoria.Core.Motori;

/// <summary>
/// <see cref="IRiquadroLocator"/> per PDF con testo nativo (spec §4.3/Fase 5). Apre il PDF per conto
/// proprio con PdfPig (non riusa <c>PdfDocumentParser</c>, un componente Memory con un suo contratto —
/// stessa scelta della spec) e cerca <c>testoSorgente</c> come sequenza di parole
/// contigue in <c>page.GetWords()</c>, unendo i box delle parole coinvolte.
///
/// <b>Flip dell'asse Y</b>: PdfPig ha origine in basso a sinistra, il browser (e ogni
/// <see cref="RiquadroPagina"/> di questo motore) in alto a sinistra. Normalizzato con
/// <c>x = box.Left / page.Width</c>, <c>y = 1 - (box.Top / page.Height)</c>,
/// <c>w = box.Width / page.Width</c>, <c>h = box.Height / page.Height</c> — coperto da un test
/// dedicato con un PDF di riferimento (spec Fase 5, criterio di accettazione).
///
/// Mai un'eccezione: un PDF non apribile (es. una scansione senza testo, o un file che non è
/// affatto un PDF) o un testo non trovato restituiscono <c>null</c> — D4, «posizione non disponibile».
/// </summary>
public sealed class PdfPigRiquadroLocator : IRiquadroLocator
{
    private static readonly CultureInfo CulturaItaliana = CultureInfo.GetCultureInfo("it-IT");

    /// <inheritdoc />
    /// <remarks>
    /// F2.6 — ordine di priorità (04-architettura-prodotto.md §5): (1) <paramref name="testoOriginale"/>
    /// sulla <paramref name="paginaSuggerita"/>; (2) <paramref name="valoreNormalizzato"/> sulla stessa
    /// pagina; (3) l'uno o l'altro in tutto il documento (comportamento di sempre, usato anche quando
    /// nessuna pagina è suggerita — l'unico caso esercitato prima di F2.6). Ogni esito, trovato o no,
    /// dichiara il <see cref="EsitoLocalizzazione.Metodo"/> usato: serve alla misura, non solo al riquadro.
    /// </remarks>
    public EsitoLocalizzazione Localizza(byte[] contenutoDocumento, string? testoOriginale, int? paginaSuggerita = null, string? valoreNormalizzato = null)
    {
        if (string.IsNullOrWhiteSpace(testoOriginale) && string.IsNullOrWhiteSpace(valoreNormalizzato))
            return EsitoLocalizzazione.NonTrovato;

        try
        {
            using var documento = PdfDocument.Open(contenutoDocumento);
            var pagine = documento.GetPages().ToList();

            if (paginaSuggerita is { } n && n >= 1 && n <= pagine.Count)
            {
                var paginaScelta = pagine[n - 1];
                if (!string.IsNullOrWhiteSpace(testoOriginale) && CercaSuPagina(paginaScelta, testoOriginale) is { } boxTestoOriginale)
                    return new EsitoLocalizzazione(CostruisciRiquadro(n, boxTestoOriginale, paginaScelta), MetodoLocalizzazioneValori.TestoOriginalePagina);
                if (!string.IsNullOrWhiteSpace(valoreNormalizzato) && CercaSuPagina(paginaScelta, valoreNormalizzato) is { } boxValore)
                    return new EsitoLocalizzazione(CostruisciRiquadro(n, boxValore, paginaScelta), MetodoLocalizzazioneValori.ValorePagina);
            }

            var testoDaCercareOvunque = !string.IsNullOrWhiteSpace(valoreNormalizzato) ? valoreNormalizzato : testoOriginale!;
            var numeroPagina = 0;
            foreach (var pagina in pagine)
            {
                numeroPagina++;
                if (CercaSuPagina(pagina, testoDaCercareOvunque) is { } box)
                    return new EsitoLocalizzazione(CostruisciRiquadro(numeroPagina, box, pagina), MetodoLocalizzazioneValori.ValoreDocumento);
            }
        }
        catch
        {
            return EsitoLocalizzazione.NonTrovato;
        }

        return EsitoLocalizzazione.NonTrovato;
    }

    /// <summary>Cerca <paramref name="testo"/> su una singola pagina — prima come valore numerico (per valore, non per stringa), poi come sequenza di parole contigue (forma diretta, e la forma data italiana se applicabile).</summary>
    private static (double Left, double Bottom, double Right, double Top)? CercaSuPagina(Page pagina, string testo)
    {
        if (TryParseImportoFlessibile(testo, out var valoreCercato) && CercaValoreNumerico(pagina, valoreCercato) is { } trovatoNumerico)
            return trovatoNumerico;

        foreach (var candidato in CandidatiTesto(testo))
        {
            if (CercaTesto(pagina, candidato) is { } trovato)
                return trovato;
        }
        return null;
    }

    /// <summary>
    /// Le forme testuali in cui cercare il valore: sempre la normalizzazione diretta, più — quando
    /// <paramref name="testoSorgente"/> è una data ISO (<c>yyyy-MM-dd</c>, come la scrive
    /// l'estrattore) — la stessa data in formato italiano <c>dd/MM/yyyy</c>, il modo in cui compare
    /// quasi sempre nei documenti reali del dominio. Senza questa seconda forma, ogni campo data
    /// obbligatorio fallisce sistematicamente (ordine delle cifre completamente diverso: "2022-07-09"
    /// non ha nulla in comune con "09/07/2022" a livello di sole cifre) — trovato eseguendo il test di
    /// accettazione di Fase 5 su un fascicolo reale del corpus.
    /// </summary>
    private static List<string> CandidatiTesto(string testoSorgente)
    {
        var candidati = new List<string> { Normalizza(testoSorgente) };
        if (DateTime.TryParseExact(testoSorgente.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var data))
            candidati.Add(Normalizza(data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)));
        return candidati.Where(c => c.Length > 0).Distinct().ToList();
    }

    /// <summary>
    /// Per un valore numerico (la maggioranza dei campi obbligatori del dominio — importi), confronta
    /// per <em>valore</em>, non per testo: "1.210,16" nel PDF (formattazione italiana) e "1210.16" (o
    /// "1345.0" contro "1.345,00" — precisione diversa) rappresentano lo stesso <c>decimal</c>, anche
    /// se le stringhe non coincidono affatto. Una sola parola PdfPig alla volta — un importo non è mai
    /// spezzato da uno spazio.
    /// </summary>
    private static (double Left, double Bottom, double Right, double Top)? CercaValoreNumerico(Page pagina, decimal valoreCercato)
    {
        foreach (var parola in pagina.GetWords())
        {
            if (TryParseImportoFlessibile(parola.Text, out var valore) && valore == valoreCercato)
            {
                var box = parola.BoundingBox;
                return (box.Left, box.Bottom, box.Right, box.Top);
            }
        }
        return null;
    }

    /// <summary>
    /// Prova prima la cultura invariante <em>senza</em> separatore delle migliaia (punto decimale —
    /// come lo scrive <c>Valore</c> di <c>CampoEstrattoGenerico</c>, mai con separatore delle
    /// migliaia), poi quella italiana con separatore delle migliaia ammesso (punto delle migliaia,
    /// virgola decimale — come tipicamente reso nel PDF, es. "1.345,00" o "242,03").
    /// <c>NumberStyles.Number</c> in cultura invariante avrebbe interpretato la virgola di "242,03"
    /// come separatore delle migliaia anziché fallire, restituendo silenziosamente 24203 invece di
    /// 242.03 — trovato eseguendo il test di accettazione di Fase 5 su un fascicolo reale del corpus:
    /// il match falliva perché il parsing "riusciva" con un valore sbagliato, non tentava mai la
    /// cultura italiana.
    /// </summary>
    private static bool TryParseImportoFlessibile(string testo, out decimal valore)
    {
        var pulito = testo.Trim().Trim('€', '$').Trim();
        const NumberStyles SenzaMigliaia = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign;
        return decimal.TryParse(pulito, SenzaMigliaia, CultureInfo.InvariantCulture, out valore)
            || decimal.TryParse(pulito, NumberStyles.Number, CulturaItaliana, out valore);
    }

    /// <summary>
    /// Cerca <paramref name="cercato"/> come sequenza di parole <em>contigue</em> a partire da ogni
    /// possibile parola di inizio. Match a prefisso stretto, non per sottostringa: l'accumulato deve
    /// restare un prefisso di <paramref name="cercato"/> a ogni parola aggiunta, altrimenti la
    /// finestra viene abbandonata subito (si passa al punto di partenza successivo). Un controllo per
    /// sola "Contains" sull'accumulato univa il box della parola <em>precedente</em> ogni volta che la
    /// concatenazione arrivava a contenere il cercato come suffisso (es. cercando "BASSO" a partire
    /// per errore da "ALTO", con "ALTO BASSO" che contiene "BASSO") — trovato e corretto con il test
    /// dedicato sul flip Y (Fase 5): il riquadro restituito si estendeva fino alla parola sbagliata.
    /// </summary>
    private static (double Left, double Bottom, double Right, double Top)? CercaTesto(Page pagina, string cercato)
    {
        var parole = pagina.GetWords().ToList();

        for (var i = 0; i < parole.Count; i++)
        {
            string? accumulato = null;
            double left = 0, bottom = 0, right = 0, top = 0;

            for (var j = i; j < parole.Count; j++)
            {
                var parolaNormalizzata = Normalizza(parole[j].Text);
                if (parolaNormalizzata.Length == 0)
                    continue;

                var candidato = accumulato is null ? parolaNormalizzata : accumulato + parolaNormalizzata;
                if (!cercato.StartsWith(candidato, StringComparison.Ordinal))
                    break;

                if (accumulato is null)
                {
                    left = parole[j].BoundingBox.Left;
                    bottom = parole[j].BoundingBox.Bottom;
                    right = parole[j].BoundingBox.Right;
                    top = parole[j].BoundingBox.Top;
                }
                else
                {
                    left = Math.Min(left, parole[j].BoundingBox.Left);
                    bottom = Math.Min(bottom, parole[j].BoundingBox.Bottom);
                    right = Math.Max(right, parole[j].BoundingBox.Right);
                    top = Math.Max(top, parole[j].BoundingBox.Top);
                }

                accumulato = candidato;
                if (accumulato == cercato)
                    return (left, bottom, right, top);
            }
        }

        return null;
    }

    private static RiquadroPagina CostruisciRiquadro(int numeroPagina, (double Left, double Bottom, double Right, double Top) box, Page pagina)
    {
        var x = box.Left / pagina.Width;
        var y = 1 - (box.Top / pagina.Height);
        var w = (box.Right - box.Left) / pagina.Width;
        var h = (box.Top - box.Bottom) / pagina.Height;
        return new RiquadroPagina(numeroPagina, x, y, w, h);
    }

    /// <summary>
    /// Tiene solo lettere e cifre, maiuscole. Deliberatamente aggressiva: rimuove anche la
    /// punteggiatura (spazi, punti, virgole, simboli di valuta) — un importo scritto "1.210,16" nel
    /// PDF (formattazione italiana: punto delle migliaia, virgola decimale) e "1210.16" nella stringa
    /// cercata (cultura invariante, come lo produce l'estrattore) normalizzano allo stesso
    /// "121016" e si riconoscono a vicenda; senza questo, quasi nessun importo numerico verrebbe mai
    /// trovato (misurato: dal 25-50% al ≥90% richiesto dal criterio di accettazione di Fase 5, sui
    /// PDF reali del corpus).
    /// </summary>
    private static string Normalizza(string testo) => new(testo.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
}
