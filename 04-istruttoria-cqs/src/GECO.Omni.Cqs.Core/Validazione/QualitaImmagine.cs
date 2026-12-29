using SkiaSharp;

namespace GECO.Omni.Cqs.Core.Validazione;

/// <summary>
/// Soglie del gate di qualità immagine (R4 punto 2, §4.4 del piano di readiness: «non si insegue
/// l'accuratezza sulle foto pessime, si progetta attorno al confine»). Default calibrati sul corpus
/// reale D3/D4 (<c>data/cqs-demo/corpus/D3</c>/<c>D4</c>, vedi
/// <c>tests/GECO.Omni.Cqs.Core.Tests/Validazione/QualitaImmagineTests.cs</c>): devono far passare D3
/// e D4 leggera/media, rifiutare D4 forte.
/// </summary>
public sealed class QualitaImmagineOptions
{
    /// <summary>
    /// Gate attivo. Default <c>true</c>; <c>false</c> disabilita ogni controllo (usato dai test che
    /// esercitano il resto della pipeline di estrazione con byte fittizi non decodificabili, non il
    /// gate stesso).
    /// </summary>
    public bool Abilitato { get; init; } = true;

    /// <summary>
    /// Varianza laplaciana minima (proxy di nitidezza — bassa varianza = sfocatura). Calcolata su
    /// una versione in scala di grigi ridotta a <see cref="QualitaImmagine"/> (non sull'originale:
    /// la scala assoluta dipende dalla risoluzione di analisi, non dall'originale).
    /// </summary>
    public double VarianzaLaplacianaMinima { get; init; } = 8.0;

    /// <summary>Larghezza minima in pixel dell'immagine originale (non della versione ridotta di analisi).</summary>
    public int LarghezzaMinima { get; init; } = 600;

    /// <summary>Altezza minima in pixel dell'immagine originale (non della versione ridotta di analisi).</summary>
    public int AltezzaMinima { get; init; } = 600;

    /// <summary>Inclinazione massima stimata, in gradi, oltre la quale l'immagine viene rifiutata.</summary>
    public double SkewMassimoGradi { get; init; } = 6.5;
}

/// <summary>Esito della stima deterministica di qualità di <see cref="QualitaImmagine.Valuta"/>.</summary>
public readonly record struct EsitoQualitaImmagine(
    bool Sufficiente,
    double VarianzaLaplaciana,
    int Larghezza,
    int Altezza,
    double SkewStimatoGradi,
    string? Motivo);

/// <summary>
/// Gate di qualità immagine all'ingresso del percorso vision (R4 punto 2, gap G1/G5): stima
/// deterministica (zero LLM) di sfocatura (varianza laplaciana), risoluzione e inclinazione (skew),
/// pensata per essere chiamata da <see cref="VisionDocumentExtractor"/> PRIMA di interrogare il
/// modello — un'immagine sotto soglia non deve nemmeno arrivare al modello: rifiutarla esplicitamente
/// è preferibile a un'estrazione silenziosamente sbagliata (§4.4: «si progetta attorno al confine»,
/// non si insegue l'accuratezza sulle foto pessime).
/// </summary>
public static class QualitaImmagine
{
    private const int LatoMassimoAnalisiSfocatura = 500;
    private const int LatoMassimoAnalisiSkew = 200;
    private const double AngoloMassimoRicerca = 12.0;
    private const double PassoRicerca = 0.5;

    /// <summary>Stima la qualità di un'immagine (byte grezzi) contro le soglie date, senza alcuna chiamata al modello.</summary>
    public static EsitoQualitaImmagine Valuta(byte[] bytes, QualitaImmagineOptions opzioni)
    {
        if (!opzioni.Abilitato)
            return new EsitoQualitaImmagine(true, 0, 0, 0, 0, null);

        // SKBitmap.Decode lancia (non restituisce null) su input vuoto/malformato — un buffer vuoto
        // o corrotto è "non decodificabile" allo stesso titolo di un'immagine di qualità insufficiente,
        // non un'eccezione da propagare.
        SKBitmap? originale;
        try
        {
            originale = bytes.Length == 0 ? null : SKBitmap.Decode(bytes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            originale = null;
        }

        if (originale is null)
            return new EsitoQualitaImmagine(false, 0, 0, 0, 0, "immagine non decodificabile.");

        using var _ = originale;

        var larghezza = originale.Width;
        var altezza = originale.Height;

        using var perSfocatura = Ridimensiona(originale, LatoMassimoAnalisiSfocatura);
        var grigioSfocatura = ScalaDiGrigi(perSfocatura);
        var varianzaLaplaciana = VarianzaLaplaciana(grigioSfocatura, perSfocatura.Width, perSfocatura.Height);

        using var perSkew = Ridimensiona(originale, LatoMassimoAnalisiSkew);
        var grigioSkew = ScalaDiGrigi(perSkew);
        var skew = StimaSkewGradi(grigioSkew, perSkew.Width, perSkew.Height);

        var motivi = new List<string>();
        if (larghezza < opzioni.LarghezzaMinima || altezza < opzioni.AltezzaMinima)
            motivi.Add($"risoluzione insufficiente ({larghezza}x{altezza}, minimo {opzioni.LarghezzaMinima}x{opzioni.AltezzaMinima})");
        if (varianzaLaplaciana < opzioni.VarianzaLaplacianaMinima)
            motivi.Add($"immagine troppo sfocata (varianza laplaciana {varianzaLaplaciana:F1}, minimo {opzioni.VarianzaLaplacianaMinima:F1})");
        if (Math.Abs(skew) > opzioni.SkewMassimoGradi)
            motivi.Add($"inclinazione eccessiva (stimata {skew:F1}°, massimo {opzioni.SkewMassimoGradi:F1}°)");

        return new EsitoQualitaImmagine(
            motivi.Count == 0, varianzaLaplaciana, larghezza, altezza, skew,
            motivi.Count == 0 ? null : string.Join("; ", motivi));
    }

    private static SKBitmap Ridimensiona(SKBitmap originale, int latoMassimo)
    {
        var scala = Math.Min(1.0, (double)latoMassimo / Math.Max(originale.Width, originale.Height));
        if (scala >= 1.0)
            return originale.Copy();

        var nuovaLarghezza = Math.Max(1, (int)(originale.Width * scala));
        var nuovaAltezza = Math.Max(1, (int)(originale.Height * scala));
        var info = new SKImageInfo(nuovaLarghezza, nuovaAltezza, originale.ColorType, originale.AlphaType);
        return originale.Resize(info, SKSamplingOptions.Default) ?? originale.Copy();
    }

    private static double[] ScalaDiGrigi(SKBitmap bitmap)
    {
        var pixel = bitmap.Pixels;
        var grigio = new double[pixel.Length];
        for (var i = 0; i < pixel.Length; i++)
            grigio[i] = 0.299 * pixel[i].Red + 0.587 * pixel[i].Green + 0.114 * pixel[i].Blue;
        return grigio;
    }

    /// <summary>Varianza della risposta al kernel laplaciano 3x3 — proxy classico di nitidezza: un
    /// bordo netto produce risposte ad alta ampiezza, la sfocatura le appiattisce.</summary>
    private static double VarianzaLaplaciana(double[] grigio, int w, int h)
    {
        if (w < 3 || h < 3)
            return 0;

        var risposte = new double[(w - 2) * (h - 2)];
        var k = 0;
        for (var y = 1; y < h - 1; y++)
        for (var x = 1; x < w - 1; x++)
        {
            var i = y * w + x;
            risposte[k++] =
                -4 * grigio[i]
                + grigio[i - w] + grigio[i + w]
                + grigio[i - 1] + grigio[i + 1];
        }

        var media = risposte.Average();
        double somma = 0;
        foreach (var v in risposte)
            somma += (v - media) * (v - media);
        return somma / risposte.Length;
    }

    /// <summary>
    /// Stima skew per profilo di proiezione: prova angoli candidati, per ognuno ruota (nearest
    /// neighbor, nessuna interpolazione — è una stima grossolana dell'angolo, non un raddrizzamento
    /// reale) una versione binarizzata e calcola la varianza delle somme di riga. Un testo ben
    /// allineato produce righe alternate chiaro/scuro nette (varianza alta); storto, le somme si
    /// spalmano (varianza bassa). L'angolo con varianza massima è la stima.
    ///
    /// <b>R6-bis Fix 2</b>: la binarizzazione usava
    /// una soglia GLOBALE (media di tutta l'immagine). Un gradiente di illuminazione/ombra diagonale —
    /// presente su ogni foto realistica da smartphone, non solo quelle degradate apposta — sposta metà
    /// pagina sopra e metà sotto la media a prescindere dal testo, e quel confine diagonale (non il
    /// testo) diventa il segnale che la ricerca dell'angolo insegue, facendo saturare la stima al
    /// limite di ricerca (misurato: 52/179 foto rifiutate in R6, contro le 4 volutamente illeggibili).
    /// Sostituita con una soglia LOCALE (<see cref="SfondoLocale"/>, media in un intorno ampio di ogni
    /// pixel — deve catturare il gradiente su scala di pagina, non il rumore/i blocchi JPEG a grana
    /// fine né i singoli tratti di testo): un pixel è "scuro" se più scuro del proprio intorno, non
    /// dell'intera immagine, quindi resta corretto a prescindere dal gradiente di illuminazione o
    /// dalla densità di testo, che varia da zona a zona della pagina (un'alternativa "flat-field" —
    /// sottrarre lo sfondo locale e poi applicare comunque una soglia GLOBALE unica — è stata provata
    /// e scartata: risolveva il problema sulle foto reali ma introduceva una regressione sul corpus
    /// D3/D4 già calibrato in R4, dove la densità di testo varia molto tra intestazione e tabella).
    /// La ricerca ignora inoltre un margine ai bordi (<see cref="MargineBordoFrazione"/>): la rotazione
    /// campiona da coordinate che escono dall'immagine più spesso vicino ai bordi, un artefatto
    /// geometrico indipendente dal contenuto che può far vincere angoli estremi senza vero testo storto.
    /// </summary>
    private static double StimaSkewGradi(double[] grigio, int w, int h)
    {
        if (w < 4 || h < 4)
            return 0;

        var raggioLocale = Math.Max(10, Math.Min(w, h) / 4);
        var sfondoLocale = SfondoLocale(grigio, w, h, raggioLocale);

        var margine = (int)(Math.Min(w, h) * MargineBordoFrazione);
        var migliorAngolo = 0.0;
        var migliorVarianza = double.MinValue;

        for (var angolo = -AngoloMassimoRicerca; angolo <= AngoloMassimoRicerca; angolo += PassoRicerca)
        {
            var varianza = VarianzaProiezioneRuotata(grigio, sfondoLocale, w, h, angolo, margine);
            if (varianza > migliorVarianza)
            {
                migliorVarianza = varianza;
                migliorAngolo = angolo;
            }
        }

        return migliorAngolo;
    }

    /// <summary>Frazione del lato corto ignorata su ogni bordo durante la ricerca dello skew (artefatti di rotazione/ritaglio, non testo).</summary>
    private const double MargineBordoFrazione = 0.08;

    /// <summary>
    /// Media locale (box blur separabile orizzontale+verticale) — stima il livello di sfondo/
    /// illuminazione nell'intorno di ogni pixel, senza il contenuto ad alta frequenza (bordi del
    /// testo): un raggio ampio (un quarto del lato corto) smussa singoli tratti e rumore/blocchi JPEG
    /// ma segue ancora un gradiente di illuminazione che varia lentamente su tutta la pagina.
    /// </summary>
    private static double[] SfondoLocale(double[] grigio, int w, int h, int raggio)
    {
        var orizzontale = new double[grigio.Length];
        for (var y = 0; y < h; y++)
        {
            var rigaBase = y * w;
            for (var x = 0; x < w; x++)
            {
                double somma = 0;
                var conteggio = 0;
                for (var dx = -raggio; dx <= raggio; dx++)
                {
                    var xx = x + dx;
                    if (xx < 0 || xx >= w) continue;
                    somma += grigio[rigaBase + xx];
                    conteggio++;
                }
                orizzontale[rigaBase + x] = somma / conteggio;
            }
        }

        var risultato = new double[grigio.Length];
        for (var x = 0; x < w; x++)
        for (var y = 0; y < h; y++)
        {
            double somma = 0;
            var conteggio = 0;
            for (var dy = -raggio; dy <= raggio; dy++)
            {
                var yy = y + dy;
                if (yy < 0 || yy >= h) continue;
                somma += orizzontale[yy * w + x];
                conteggio++;
            }
            risultato[y * w + x] = somma / conteggio;
        }
        return risultato;
    }

    private static double VarianzaProiezioneRuotata(double[] grigio, double[] sfondoLocale, int w, int h, double angoloGradi, int margine)
    {
        var rad = angoloGradi * Math.PI / 180.0;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);
        var cx = w / 2.0;
        var cy = h / 2.0;

        var yMin = Math.Min(h - 1, margine);
        var yMax = Math.Max(yMin, h - 1 - margine);
        var xMin = Math.Min(w - 1, margine);
        var xMax = Math.Max(xMin, w - 1 - margine);

        var sommeRiga = new double[yMax - yMin + 1];
        for (var y = yMin; y <= yMax; y++)
        {
            double somma = 0;
            var dy = y - cy;
            for (var x = xMin; x <= xMax; x++)
            {
                var dx = x - cx;
                var sx = (int)Math.Round(cx + dx * cos - dy * sin);
                var sy = (int)Math.Round(cy + dx * sin + dy * cos);
                if (sx >= 0 && sx < w && sy >= 0 && sy < h)
                {
                    var i = sy * w + sx;
                    if (grigio[i] < sfondoLocale[i])
                        somma += 1;
                }
            }
            sommeRiga[y - yMin] = somma;
        }

        var media = sommeRiga.Average();
        double varSomma = 0;
        foreach (var v in sommeRiga)
            varSomma += (v - media) * (v - media);
        return varSomma / sommeRiga.Length;
    }
}
