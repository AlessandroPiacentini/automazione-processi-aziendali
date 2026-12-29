using System.Text.Json;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Demo;

/// <summary>
/// Punto UNICO (ORDINE-LAVORO-PRODOTTO-CQS.md, 31 agosto 2026 — "il difetto più grave di tutto il
/// progetto") per leggere un valore al confine tool→traduttore. Prima di questo file, ogni
/// <c>Su*Completato</c> leggeva un campo booleano ATTESO con l'idioma
/// <c>TryGetProperty(x, out v) &amp;&amp; v.GetBoolean()</c> — che tratta "la proprietà non c'è" (lo
/// strumento è fallito: eccezione, JSON malformato, contratto violato) esattamente come "la proprietà
/// c'è e vale falso" (l'esito legittimo di un controllo che ha girato). Corretto una volta (D1.1, su
/// <c>coerente</c>), mai generalizzato — <c>match</c> (screening AML) ha ripetuto lo stesso idioma senza
/// che nessuno se ne accorgesse: uno screening antiriciclaggio, obbligo di legge, che uno strumento
/// fallito libera in silenzio è il caso peggiore possibile di questa classe di difetto.
///
/// REGOLA DI PRODOTTO: al confine tool→traduttore, l'assenza di una proprietà ATTESA (booleana o di
/// altro tipo previsto) è SEMPRE un errore dello strumento, mai un esito negativo — un controllo che non
/// ha potuto girare non è un controllo superato. Nessun punto di <c>GECO.Omni.App.IstruttoriaDemoWeb.Demo</c>
/// deve chiamare <see cref="JsonElement.GetBoolean"/> direttamente: enforced da
/// <c>IdiomaConfineToolTraduttoreTests</c> (App.IstruttoriaDemoWeb.Tests), che scansiona i sorgenti di
/// questo namespace e fallisce se <c>.GetBoolean()</c> compare fuori da questo file — non un helper che
/// si può ignorare, un pattern reso impossibile da scrivere altrove senza far fallire la build dei test.
/// </summary>
internal static class LetturaAttesaJson
{
    /// <summary>
    /// Una proprietà booleana che lo strumento DEVE sempre restituire (es. <c>match</c>/<c>completa</c>/
    /// <c>coerente</c>/<c>campo_critico_senza_corroborazione</c>/<c>disaccordo_critico</c> — tutte
    /// calcolate incondizionatamente dal tool corrispondente, mai omesse in un esito legittimo).
    /// Restituisce <c>false</c> — con <paramref name="erroreStrumento"/> valorizzato — sia quando la
    /// proprietà non c'è, sia quando c'è ma non è un booleano: in entrambi i casi il chiamante NON deve
    /// trattare il controllo come concluso (mai un <c>EmettiStage(..., "pass"/"block", ...)</c>) — deve
    /// lasciarlo non-terminale, così la rete di sicurezza P1 (<c>CapacitaAttiveNonTerminali</c>) lo
    /// segnala onestamente come "controllo non concluso".
    /// </summary>
    public static bool ProvaLeggere(JsonElement radice, string proprieta, out bool valore, out string? erroreStrumento)
    {
        if (!radice.TryGetProperty(proprieta, out var elemento))
        {
            valore = false;
            erroreStrumento = $"lo strumento non ha restituito la proprietà attesa '{proprieta}'.";
            return false;
        }

        if (elemento.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            valore = false;
            erroreStrumento = $"la proprietà '{proprieta}' non è un booleano (tipo restituito: {elemento.ValueKind}).";
            return false;
        }

        valore = elemento.GetBoolean();
        erroreStrumento = null;
        return true;
    }

    /// <summary>
    /// Una proprietà stringa OPZIONALE — assente (o <c>null</c>) è legittimo per costruzione (es. un
    /// campo che l'estrattore non è riuscito a leggere dal documento: non un errore dello strumento, un
    /// dato genuinamente mancante). Se PRESENTE con un tipo diverso da stringa, però, è comunque un
    /// contratto violato — non va scartato in silenzio come se il campo non fosse mai stato estratto
    /// (indistinguibile altrimenti dal caso legittimo): il chiamante decide come renderlo visibile.
    /// </summary>
    public static bool ProvaLeggereOpzionale(JsonElement contenitore, string proprieta, out string? valore, out string? erroreStrumento)
    {
        if (!contenitore.TryGetProperty(proprieta, out var elemento) || elemento.ValueKind == JsonValueKind.Null)
        {
            valore = null;
            erroreStrumento = null;
            return true;
        }

        if (elemento.ValueKind != JsonValueKind.String)
        {
            valore = null;
            erroreStrumento = $"la proprietà '{proprieta}' non è una stringa (tipo restituito: {elemento.ValueKind}).";
            return false;
        }

        valore = elemento.GetString();
        erroreStrumento = null;
        return true;
    }
}
