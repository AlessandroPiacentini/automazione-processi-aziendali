namespace GECO.Omni.Istruttoria.Core.Orchestrazione;

/// <summary>
/// F2.5 (22/09): concorrenza e resilienza di <see cref="OrchestratoreIstruttoria"/>. Nessun default
/// "aggressivo": <paramref name="ConcorrenzaEstrazione"/> a 4 (un fascicolo tipico ha 8-9 documenti, non
/// serve di più per saturare un provider economico), 3 tentativi con backoff esponenziale a partire da
/// 500ms (500ms/1s/2s) solo su errori transitori (<c>AiHttpException</c> con <c>Status</c> 429 o 5xx —
/// mai su un 4xx diverso, che è un errore di richiesta, non transitorio), timeout per chiamata 60s.
/// </summary>
/// <param name="ConcorrenzaEstrazione">Quante estrazioni documento possono girare in parallelo.</param>
/// <param name="TentativiMassimi">Tentativi totali per chiamata (1 = nessun retry).</param>
/// <param name="BackoffIniziale">Attesa prima del primo retry — raddoppia ad ogni tentativo successivo.</param>
/// <param name="TimeoutChiamata">Timeout per singola chiamata (estrazione, classificazione, AML, giudice).</param>
public sealed record OpzioniOrchestratore(
    int ConcorrenzaEstrazione = 4,
    int TentativiMassimi = 3,
    TimeSpan? BackoffIniziale = null,
    TimeSpan? TimeoutChiamata = null)
{
    /// <summary>Il backoff dichiarato, o il default (500ms) se non impostato.</summary>
    public TimeSpan BackoffEffettivo => BackoffIniziale ?? TimeSpan.FromMilliseconds(500);

    /// <summary>Il timeout dichiarato, o il default (60s) se non impostato.</summary>
    public TimeSpan TimeoutEffettivo => TimeoutChiamata ?? TimeSpan.FromSeconds(60);
}
