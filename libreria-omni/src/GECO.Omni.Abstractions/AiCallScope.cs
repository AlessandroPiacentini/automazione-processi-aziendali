namespace GECO.Omni.Abstractions;

/// <summary>
/// Lo <b>scope ambientale</b> di una chiamata a un modello: chi la fa (<c>client</c>, il punto di chiamata) e per quale flusso (<c>origin</c>:
/// simulatore, agente, crawler, giudice…). Un'applicazione lo imposta ai suoi punti di ingresso (il controller dell'assistente, l'esecuzione di un
/// crawler, una pagina) e il sink dei consumi lo legge, nello stesso flusso asincrono, per attribuire la riga.
///
/// <para>
/// <b>Precedenza chiave per chiave</b>: i metadati della richiesta (<c>omni.client</c>, <c>omni.origin</c>) vincono sullo scope; lo scope vince su
/// «non attribuito». Un client che dichiara il proprio <c>omni.client</c> eredita l'origine dallo scope: lo stesso estrattore ha origine
/// diversa a seconda di chi lo chiama.
/// </para>
/// <para>
/// Scope annidati: quello interno cambia solo le chiavi che imposta, le altre le eredita da fuori. È un <see cref="AsyncLocal{T}"/>: regge
/// dove il flusso della chiamata è lo stesso di chi ha aperto lo scope, <b>non</b> per portare un'informazione da un'altra richiesta (per quello
/// c'è il file di contesto di omni-diag).
/// </para>
/// </summary>
public static class AiCallScope
{
    private static readonly AsyncLocal<Frame?> Corrente = new();

    private sealed record Frame(Frame? Padre, string? Client, string? Origin);

    /// <summary>Apre uno scope; si chiude con <see cref="IDisposable.Dispose"/> (di norma in un <c>using</c>).</summary>
    public static IDisposable Begin(string? client = null, string? origin = null)
    {
        var padre = Corrente.Value;
        Corrente.Value = new Frame(padre, string.IsNullOrWhiteSpace(client) ? null : client.Trim(),
            string.IsNullOrWhiteSpace(origin) ? null : origin.Trim());
        return new Chiusura(padre);
    }

    /// <summary>Il client dello scope corrente (il più interno che lo imposta), o null.</summary>
    public static string? Client => Risali(f => f.Client);

    /// <summary>L'origine dello scope corrente (la più interna che la imposta), o null.</summary>
    public static string? Origin => Risali(f => f.Origin);

    private static string? Risali(Func<Frame, string?> chiave)
    {
        for (var f = Corrente.Value; f is not null; f = f.Padre)
            if (chiave(f) is { } valore) return valore;
        return null;
    }

    private sealed class Chiusura(Frame? ripristina) : IDisposable
    {
        private bool _chiuso;

        public void Dispose()
        {
            if (_chiuso) return;
            _chiuso = true;
            Corrente.Value = ripristina;
        }
    }
}
